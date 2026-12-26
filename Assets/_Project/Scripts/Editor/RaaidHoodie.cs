using System.Collections.Generic;
using System.IO;
using ApexSingularity.Player;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ApexSingularity.EditorTools
{
    /// <summary>
    /// Makes Raaid's black hoodie from his own body mesh (patch 31), so it bends exactly as he does and needs no download.
    ///  1. The torso and arms of the skin are copied, pushed outward and smoothed into loose cloth.
    ///  2. A kangaroo pocket is laid on the front and a hood hangs down the back.
    ///  3. The skin that the cloth fully covers is removed, so it can never poke through.
    /// Sizes below are metres on a 1.85 m body. Change them and rebuild the alley.
    /// </summary>
    public static class RaaidHoodie
    {
        private const string Folder = "Assets/_Project/Art/Characters/Raaid";
        private const string MaterialFolder = "Assets/_Project/Art/Materials";
        private const float HipsToHead = 0.68f;

        private const float TorsoLoose = 0.028f;
        private const float ArmLoose = 0.018f;
        private const float HemBelowHips = 0.03f;
        private const float PocketBottom = 0.02f;   // above the hips
        private const float PocketTop = 0.22f;
        private const float PocketHalfWidth = 0.15f;
        private const float PocketPuff = 0.05f;

        private enum Cloth { None, Torso, Arm, Leg }

        /// <summary>Editor scripts read the mesh data, so the body file has to allow it.</summary>
        public static void MakeReadable(string modelPath)
        {
            ModelImporter importer = AssetImporter.GetAtPath(modelPath) as ModelImporter;
            if (importer == null || importer.isReadable) return;
            importer.isReadable = true;
            importer.SaveAndReimport();
        }

        // The mesh being worked on. Everything is in the mesh's own space, measured from the bind pose.
        private class Body
        {
            public Vector3[] vertices, normals;
            public BoneWeight[] weights;
            public Matrix4x4[] binds;
            public Transform[] bones;
            public Dictionary<Transform, HumanBodyBones> human = new Dictionary<Transform, HumanBodyBones>();
            public HumanBodyBones?[] part;
            public Vector3 hips, up, right, forward;
            public float metre; // how long one metre is in mesh units

            public int BoneIndex(HumanBodyBones bone)
            {
                for (int i = 0; i < bones.Length; i++)
                {
                    HumanBodyBones found;
                    if (bones[i] != null && human.TryGetValue(bones[i], out found) && found == bone) return i;
                }
                return -1;
            }

            public Vector3 BonePoint(HumanBodyBones bone)
            {
                int i = BoneIndex(bone);
                return i < 0 ? Vector3.zero : binds[i].inverse.MultiplyPoint3x4(Vector3.zero);
            }

            public float Height(Vector3 p) { return Vector3.Dot(p - hips, up) / metre; }

            // How much of a vertex follows one kind of bone (0 to 1).
            public float Share(int vertex, Cloth cloth)
            {
                BoneWeight w = weights[vertex];
                float sum = 0f;
                if (ClothOf(part[w.boneIndex0]) == cloth) sum += w.weight0;
                if (ClothOf(part[w.boneIndex1]) == cloth) sum += w.weight1;
                if (ClothOf(part[w.boneIndex2]) == cloth) sum += w.weight2;
                if (ClothOf(part[w.boneIndex3]) == cloth) sum += w.weight3;
                return sum;
            }
        }

        // The finished cloth: two pieces (hoodie, pocket) in one mesh.
        private class Sewing
        {
            public List<Vector3> vertices = new List<Vector3>();
            public List<Vector3> normals = new List<Vector3>();
            public List<BoneWeight> weights = new List<BoneWeight>();
            public List<int> hoodie = new List<int>();
            public List<int> pocket = new List<int>();
        }

        public static void Dress(GameObject root, GameObject bodyObject)
        {
            Animator animator = bodyObject.GetComponent<Animator>();
            SkinnedMeshRenderer skin = null;
            foreach (SkinnedMeshRenderer renderer in bodyObject.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (renderer.sharedMesh != null && (skin == null || renderer.sharedMesh.vertexCount > skin.sharedMesh.vertexCount)) skin = renderer;
            }
            if (animator == null || skin == null)
            {
                Debug.LogWarning("[RaaidHoodie] No skinned body found, so no hoodie.");
                return;
            }

            Body body = Read(skin, animator);
            if (body == null) return;

            Sewing sewing = new Sewing();
            int[] weld;
            bool[] covered;
            SewShell(body, skin.sharedMesh, sewing, out weld, out covered);
            if (sewing.hoodie.Count == 0)
            {
                Debug.LogWarning("[RaaidHoodie] Found nothing to cover, so no hoodie.");
                return;
            }
            int shellVertices = sewing.vertices.Count;
            int[] shellTriangles = sewing.hoodie.ToArray();
            SewPocket(body, sewing, shellTriangles);
            SewHood(body, sewing, shellVertices, shellTriangles);

            Directory.CreateDirectory(Folder);

            Mesh cloth = new Mesh { name = "SK_Raaid_Hoodie" };
            if (sewing.vertices.Count > 65000) cloth.indexFormat = IndexFormat.UInt32;
            cloth.SetVertices(sewing.vertices);
            cloth.SetNormals(sewing.normals);
            cloth.boneWeights = sewing.weights.ToArray();
            cloth.bindposes = body.binds;
            cloth.subMeshCount = 2;
            cloth.SetTriangles(sewing.hoodie, 0);
            cloth.SetTriangles(sewing.pocket, 1);
            cloth.RecalculateBounds();

            GameObject hoodie = new GameObject("Hoodie");
            hoodie.transform.SetParent(skin.transform.parent, false);
            hoodie.transform.localPosition = skin.transform.localPosition;
            hoodie.transform.localRotation = skin.transform.localRotation;
            hoodie.transform.localScale = skin.transform.localScale;
            SkinnedMeshRenderer worn = hoodie.AddComponent<SkinnedMeshRenderer>();
            worn.sharedMesh = Save(cloth, Folder + "/SK_Raaid_Hoodie.asset");
            worn.bones = body.bones;
            worn.rootBone = skin.rootBone;
            Bounds bounds = skin.localBounds;
            bounds.Expand(bounds.size.magnitude * 0.1f);
            worn.localBounds = bounds;
            worn.sharedMaterials = new[]
            {
                Fabric("M_RaaidHoodie", new Color(0.022f, 0.022f, 0.027f)),
                Fabric("M_RaaidHoodiePocket", new Color(0.04f, 0.04f, 0.048f))
            };

            skin.sharedMesh = Save(Trim(skin.sharedMesh, weld, covered), Folder + "/SK_Raaid_Body_UnderHoodie.asset");

            PocketHands hands = root.AddComponent<PocketHands>();
            hands.animator = animator;
            hands.leftAnchor = Anchor(body, sewing, shellTriangles, -1f);
            hands.rightAnchor = Anchor(body, sewing, shellTriangles, 1f);
        }

        private static Body Read(SkinnedMeshRenderer skin, Animator animator)
        {
            Mesh mesh = skin.sharedMesh;
            Body body = new Body
            {
                vertices = mesh.vertices,
                normals = mesh.normals,
                weights = mesh.boneWeights,
                binds = mesh.bindposes,
                bones = skin.bones
            };
            if (body.weights.Length != body.vertices.Length || body.normals.Length != body.vertices.Length) return null;

            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                Transform t = animator.GetBoneTransform((HumanBodyBones)i);
                if (t != null) body.human[t] = (HumanBodyBones)i;
            }
            // Twist bones and the like belong to the nearest human bone above them.
            body.part = new HumanBodyBones?[body.bones.Length];
            for (int i = 0; i < body.bones.Length; i++)
            {
                Transform t = body.bones[i];
                while (t != null && !body.human.ContainsKey(t)) t = t.parent;
                if (t != null) body.part[i] = body.human[t];
            }

            if (body.BoneIndex(HumanBodyBones.Hips) < 0 || body.BoneIndex(HumanBodyBones.Head) < 0 || body.BoneIndex(HumanBodyBones.Spine) < 0
                || body.BoneIndex(HumanBodyBones.LeftUpperArm) < 0 || body.BoneIndex(HumanBodyBones.RightUpperArm) < 0)
            {
                Debug.LogWarning("[RaaidHoodie] The body mesh is missing a main bone, so no hoodie.");
                return null;
            }

            body.hips = body.BonePoint(HumanBodyBones.Hips);
            Vector3 toHead = body.BonePoint(HumanBodyBones.Head) - body.hips;
            body.up = toHead.normalized;
            body.metre = toHead.magnitude / HipsToHead;
            body.right = Vector3.ProjectOnPlane(body.BonePoint(HumanBodyBones.RightUpperArm) - body.BonePoint(HumanBodyBones.LeftUpperArm), body.up).normalized;
            body.forward = Vector3.Cross(body.right, body.up).normalized;
            // The toes point forward. Use them to make sure "forward" is not backward.
            if (body.BoneIndex(HumanBodyBones.LeftToes) >= 0 && body.BoneIndex(HumanBodyBones.LeftFoot) >= 0
                && Vector3.Dot(body.BonePoint(HumanBodyBones.LeftToes) - body.BonePoint(HumanBodyBones.LeftFoot), body.forward) < 0f)
            {
                body.forward = -body.forward;
            }
            return body;
        }

        private static Cloth ClothOf(HumanBodyBones? bone)
        {
            if (bone == null) return Cloth.None;
            switch (bone.Value)
            {
                case HumanBodyBones.Hips:
                case HumanBodyBones.Spine:
                case HumanBodyBones.Chest:
                case HumanBodyBones.UpperChest:
                case HumanBodyBones.LeftShoulder:
                case HumanBodyBones.RightShoulder:
                    return Cloth.Torso;
                case HumanBodyBones.LeftUpperArm:
                case HumanBodyBones.RightUpperArm:
                case HumanBodyBones.LeftLowerArm:
                case HumanBodyBones.RightLowerArm:
                    return Cloth.Arm;
                case HumanBodyBones.LeftUpperLeg:
                case HumanBodyBones.RightUpperLeg:
                    return Cloth.Leg;
                default:
                    return Cloth.None;
            }
        }

        // ---------------------------------------------------------------- the hoodie itself

        private static void SewShell(Body body, Mesh mesh, Sewing sewing, out int[] weld, out bool[] covered)
        {
            int count = body.vertices.Length;

            // Vertices that sit on the same spot (UV seams) must move together, or the cloth splits.
            weld = new int[count];
            Dictionary<Vector3Int, int> spots = new Dictionary<Vector3Int, int>();
            float grid = body.metre * 0.0005f;
            for (int v = 0; v < count; v++)
            {
                Vector3 p = body.vertices[v] / grid;
                Vector3Int key = new Vector3Int(Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.y), Mathf.RoundToInt(p.z));
                int id;
                if (!spots.TryGetValue(key, out id)) { id = spots.Count; spots[key] = id; }
                weld[v] = id;
            }
            int spotsCount = spots.Count;

            covered = new bool[count];
            for (int v = 0; v < count; v++)
            {
                float arm = body.Share(v, Cloth.Arm);
                float torso = body.Share(v, Cloth.Torso);
                if (arm + torso + body.Share(v, Cloth.Leg) < 0.5f) continue;    // head, neck, hands, feet
                if (arm < 0.5f && body.Height(body.vertices[v]) < -HemBelowHips) continue; // below the hem
                covered[v] = true;
            }

            List<int> chosen = new List<int>();
            int[] all = mesh.triangles;
            for (int i = 0; i < all.Length; i += 3)
            {
                if (covered[all[i]] && covered[all[i + 1]] && covered[all[i + 2]])
                {
                    chosen.Add(all[i]); chosen.Add(all[i + 1]); chosen.Add(all[i + 2]);
                }
            }

            Vector3[] skin = new Vector3[spotsCount];
            Vector3[] outward = new Vector3[spotsCount];
            float[] loose = new float[spotsCount];
            for (int v = 0; v < count; v++)
            {
                int id = weld[v];
                skin[id] = body.vertices[v];
                outward[id] += body.normals[v];
                loose[id] = Mathf.Lerp(TorsoLoose, ArmLoose, body.Share(v, Cloth.Arm)) * body.metre;
            }
            Vector3[] cloth = new Vector3[spotsCount];
            for (int id = 0; id < spotsCount; id++)
            {
                outward[id] = outward[id].normalized;
                cloth[id] = skin[id] + outward[id] * loose[id];
            }

            // Who is next to whom, and which edges are openings (used by one triangle only).
            HashSet<int>[] near = new HashSet<int>[spotsCount];
            Dictionary<long, int> edges = new Dictionary<long, int>();
            for (int i = 0; i < chosen.Count; i += 3)
            {
                for (int k = 0; k < 3; k++)
                {
                    int a = weld[chosen[i + k]], b = weld[chosen[i + (k + 1) % 3]];
                    if (a == b) continue;
                    if (near[a] == null) near[a] = new HashSet<int>();
                    if (near[b] == null) near[b] = new HashSet<int>();
                    near[a].Add(b);
                    near[b].Add(a);
                    long key = (long)Mathf.Min(a, b) * spotsCount + Mathf.Max(a, b);
                    int uses;
                    edges.TryGetValue(key, out uses);
                    edges[key] = uses + 1;
                }
            }
            List<int>[] rim = new List<int>[spotsCount];
            foreach (KeyValuePair<long, int> edge in edges)
            {
                if (edge.Value != 1) continue;
                int a = (int)(edge.Key / spotsCount), b = (int)(edge.Key % spotsCount);
                if (rim[a] == null) rim[a] = new List<int>();
                if (rim[b] == null) rim[b] = new List<int>();
                rim[a].Add(b);
                rim[b].Add(a);
            }

            // Smooth the muscles away. Openings are smoothed only along their own edge, so they do not shrink.
            for (int pass = 0; pass < 14; pass++)
            {
                Vector3[] next = (Vector3[])cloth.Clone();
                for (int id = 0; id < spotsCount; id++)
                {
                    if (near[id] == null) continue;
                    ICollection<int> friends = rim[id] != null ? (ICollection<int>)rim[id] : near[id];
                    Vector3 sum = Vector3.zero;
                    foreach (int other in friends) sum += cloth[other];
                    next[id] = Vector3.Lerp(cloth[id], sum / friends.Count, 0.5f);
                    float standOff = Vector3.Dot(next[id] - skin[id], outward[id]);
                    float least = loose[id] * 0.8f;
                    if (standOff < least) next[id] += outward[id] * (least - standOff);
                }
                cloth = next;
            }

            // A straight hem.
            for (int id = 0; id < spotsCount; id++)
            {
                if (rim[id] == null) continue;
                float h = body.Height(cloth[id]);
                if (Mathf.Abs(h + HemBelowHips) < 0.05f) cloth[id] += body.up * ((-HemBelowHips - h) * body.metre);
            }

            Vector3[] smooth = new Vector3[spotsCount];
            for (int i = 0; i < chosen.Count; i += 3)
            {
                int a = weld[chosen[i]], b = weld[chosen[i + 1]], c = weld[chosen[i + 2]];
                Vector3 face = Vector3.Cross(cloth[b] - cloth[a], cloth[c] - cloth[a]);
                smooth[a] += face; smooth[b] += face; smooth[c] += face;
            }

            Dictionary<int, int> moved = new Dictionary<int, int>();
            foreach (int v in chosen)
            {
                int index;
                if (!moved.TryGetValue(v, out index))
                {
                    index = sewing.vertices.Count;
                    moved[v] = index;
                    sewing.vertices.Add(cloth[weld[v]]);
                    Vector3 normal = smooth[weld[v]].normalized;
                    sewing.normals.Add(Vector3.Dot(normal, outward[weld[v]]) < 0f ? -normal : normal);
                    sewing.weights.Add(body.weights[v]);
                }
                sewing.hoodie.Add(index);
            }
        }

        // The skin well inside the cloth is removed. One ring is kept by every opening so there is no gap to see through.
        private static Mesh Trim(Mesh original, int[] weld, bool[] covered)
        {
            int[] all = original.triangles;
            HashSet<int> open = new HashSet<int>();
            for (int i = 0; i < all.Length; i += 3)
            {
                if (covered[all[i]] && covered[all[i + 1]] && covered[all[i + 2]]) continue;
                open.Add(weld[all[i]]); open.Add(weld[all[i + 1]]); open.Add(weld[all[i + 2]]);
            }
            HashSet<int> wider = new HashSet<int>(open);
            for (int i = 0; i < all.Length; i += 3)
            {
                if (open.Contains(weld[all[i]]) || open.Contains(weld[all[i + 1]]) || open.Contains(weld[all[i + 2]]))
                {
                    wider.Add(weld[all[i]]); wider.Add(weld[all[i + 1]]); wider.Add(weld[all[i + 2]]);
                }
            }

            Mesh trimmed = Object.Instantiate(original);
            trimmed.name = "SK_Raaid_Body_UnderHoodie";
            for (int s = 0; s < original.subMeshCount; s++)
            {
                int[] triangles = original.GetTriangles(s);
                List<int> kept = new List<int>();
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                    if (!wider.Contains(weld[a]) && !wider.Contains(weld[b]) && !wider.Contains(weld[c])) continue;
                    kept.Add(a); kept.Add(b); kept.Add(c);
                }
                trimmed.SetTriangles(kept, s);
            }
            return trimmed;
        }

        // ---------------------------------------------------------------- pocket, hood, anchors

        private static float PocketWidth(float v)
        {
            return v < 0.35f ? PocketHalfWidth : Mathf.Lerp(PocketHalfWidth, PocketHalfWidth * 0.6f, (v - 0.35f) / 0.65f);
        }

        private static void SewPocket(Body body, Sewing sewing, int[] shell)
        {
            const int columns = 15, rows = 10;
            int first = sewing.vertices.Count;
            for (int r = 0; r < rows; r++)
            {
                float v = r / (rows - 1f);
                for (int c = 0; c < columns; c++)
                {
                    float u = c / (columns - 1f) * 2f - 1f;
                    // Closed along top and bottom, a little open at the slanted sides where the hands go in.
                    float puff = 0.006f + PocketPuff * Mathf.Sin(v * Mathf.PI) * (1f - 0.5f * u * u);
                    int nearest;
                    Vector3 point = Surface(body, sewing, shell, u * PocketWidth(v), Mathf.Lerp(PocketBottom, PocketTop, v), 1f, out nearest);
                    sewing.vertices.Add(point + body.forward * puff * body.metre);
                    sewing.normals.Add(body.forward);
                    sewing.weights.Add(sewing.weights[nearest]);
                }
            }
            Grid(sewing, sewing.pocket, first, columns, rows, body.forward);
        }

        private static void SewHood(Body body, Sewing sewing, int shellVertices, int[] shell)
        {
            const int columns = 15, rows = 8;
            float m = body.metre;
            Vector3 neck = body.BoneIndex(HumanBodyBones.Neck) >= 0 ? body.BonePoint(HumanBodyBones.Neck)
                : Vector3.Lerp(body.hips, body.BonePoint(HumanBodyBones.Head), 0.85f);
            int first = sewing.vertices.Count;
            for (int r = 0; r < rows; r++)
            {
                float t = r / (rows - 1f);
                for (int c = 0; c < columns; c++)
                {
                    float a = c / (columns - 1f) * 2f - 1f;
                    float angle = a * 105f * Mathf.Deg2Rad;
                    Vector3 rim = neck + (body.right * Mathf.Sin(angle) - body.forward * Mathf.Cos(angle)) * 0.095f * m
                        + body.up * (0.03f * Mathf.Cos(angle) * m);
                    int nearest;
                    Vector3 tip = Surface(body, sewing, shell, a * 0.11f, body.Height(neck) - 0.21f + 0.07f * a * a, -1f, out nearest)
                        - body.forward * 0.012f * m;
                    Vector3 p = Vector3.Lerp(rim, tip, t) - body.forward * (Mathf.Sin(t * Mathf.PI) * 0.065f * (1f - 0.6f * a * a) * m);

                    // Keep it outside the cloth, and move it with the nearest part of the shoulders.
                    nearest = 0;
                    float best = float.MaxValue;
                    for (int i = 0; i < shellVertices; i++)
                    {
                        float d = (sewing.vertices[i] - p).sqrMagnitude;
                        if (d < best) { best = d; nearest = i; }
                    }
                    float outside = Vector3.Dot(p - sewing.vertices[nearest], sewing.normals[nearest]);
                    if (outside < 0.012f * m) p += sewing.normals[nearest] * (0.012f * m - outside);

                    sewing.vertices.Add(p);
                    sewing.normals.Add(-body.forward);
                    sewing.weights.Add(sewing.weights[nearest]);
                }
            }
            Grid(sewing, sewing.hoodie, first, columns, rows, -body.forward);
        }

        // Triangles and smooth normals for a grid of points.
        private static void Grid(Sewing sewing, List<int> triangles, int first, int columns, int rows, Vector3 facing)
        {
            Vector3[] sum = new Vector3[columns * rows];
            for (int r = 0; r < rows - 1; r++)
            {
                for (int c = 0; c < columns - 1; c++)
                {
                    int a = first + r * columns + c, b = a + 1, d = a + columns, e = d + 1;
                    int[] quad = { a, b, d, b, e, d };
                    for (int k = 0; k < 6; k += 3)
                    {
                        Vector3 face = Vector3.Cross(sewing.vertices[quad[k + 1]] - sewing.vertices[quad[k]], sewing.vertices[quad[k + 2]] - sewing.vertices[quad[k]]);
                        if (Vector3.Dot(face, facing) < 0f) face = -face;
                        for (int j = 0; j < 3; j++) sum[quad[k + j] - first] += face;
                        for (int j = 0; j < 3; j++) triangles.Add(quad[k + j]);
                    }
                }
            }
            for (int i = 0; i < sum.Length; i++)
            {
                if (sum[i] != Vector3.zero) sewing.normals[first + i] = sum[i].normalized;
            }
        }

        // The point on the front (side = 1) or back (side = -1) of the cloth at "x" metres right and "y" metres above the hips.
        private static Vector3 Surface(Body body, Sewing sewing, int[] shell, float x, float y, float side, out int nearest)
        {
            Vector3 flat = body.hips + body.right * (x * body.metre) + body.up * (y * body.metre);
            Vector3 origin = flat + body.forward * (side * body.metre);
            Vector3 direction = -body.forward * side;
            float best = float.MaxValue;
            nearest = -1;
            for (int i = 0; i < shell.Length; i += 3)
            {
                Vector3 a = sewing.vertices[shell[i]];
                Vector3 e1 = sewing.vertices[shell[i + 1]] - a;
                Vector3 e2 = sewing.vertices[shell[i + 2]] - a;
                Vector3 p = Vector3.Cross(direction, e2);
                float det = Vector3.Dot(e1, p);
                if (Mathf.Abs(det) < 1e-12f) continue;
                Vector3 s = origin - a;
                float u = Vector3.Dot(s, p) / det;
                if (u < 0f || u > 1f) continue;
                Vector3 q = Vector3.Cross(s, e1);
                float v = Vector3.Dot(direction, q) / det;
                if (v < 0f || u + v > 1f) continue;
                float t = Vector3.Dot(e2, q) / det;
                if (t > 0f && t < best) { best = t; nearest = shell[i]; }
            }
            if (nearest >= 0) return origin + direction * best;

            // The ray missed (past the side of the body): take the closest cloth vertex's depth.
            float closest = float.MaxValue;
            nearest = shell[0];
            foreach (int index in shell)
            {
                float d = Vector3.ProjectOnPlane(sewing.vertices[index] - flat, body.forward).sqrMagnitude
                    - Vector3.Dot(sewing.vertices[index] - flat, body.forward * side) * 0.001f * body.metre;
                if (d < closest) { closest = d; nearest = index; }
            }
            return flat + body.forward * Vector3.Dot(sewing.vertices[nearest] - flat, body.forward);
        }

        // Where a wrist goes: just inside a side opening of the pocket. Carried by the spine.
        private static Transform Anchor(Body body, Sewing sewing, int[] shell, float side)
        {
            const float v = 0.45f;
            int nearest;
            Vector3 point = Surface(body, sewing, shell, side * PocketWidth(v) * 1.05f, Mathf.Lerp(PocketBottom, PocketTop, v), 1f, out nearest)
                + body.forward * ((PocketPuff * 0.5f + 0.008f) * body.metre);
            int spine = body.BoneIndex(HumanBodyBones.Spine);
            GameObject anchor = new GameObject(side < 0f ? "PocketAnchor_L" : "PocketAnchor_R");
            anchor.transform.SetParent(body.bones[spine], false);
            anchor.transform.localPosition = body.binds[spine].MultiplyPoint3x4(point);
            return anchor.transform;
        }

        // ---------------------------------------------------------------- assets

        // Overwrites the saved file in place, so it keeps its identity in Git.
        private static Mesh Save(Mesh mesh, string path)
        {
            Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (saved == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            saved.Clear();
            EditorUtility.CopySerialized(mesh, saved);
            EditorUtility.SetDirty(saved);
            return saved;
        }

        private static Material Fabric(string name, Color color)
        {
            string path = MaterialFolder + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material; // your own changes to the colour are kept

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            material = new Material(shader != null ? shader : Shader.Find("Standard"));
            material.SetColor("_BaseColor", color);
            material.SetColor("_Color", color);
            material.SetFloat("_Smoothness", 0.12f);
            material.SetFloat("_Glossiness", 0.12f);
            material.SetFloat("_Cull", 0f); // draw the inside too: you can see into the cuffs and the hood
            material.doubleSidedGI = true;
            AssetDatabase.CreateAsset(material, path);
            return material;
        }
    }
}
