using UnityEngine;

namespace Anatomy
{
    /// <summary>Mesh utilities for the bench UI.</summary>
    public static class InstrumentMesh
    {
        static Mesh s_Grid32;

        static Mesh s_Box;

        /// <summary>
        /// Unit cube centred on the origin, with unwelded faces so each has a flat
        /// normal. Used for the drawer shells, which are scaled to size - the volume
        /// shader measures its edges in object space, so it always sees half extents
        /// of 0.5 regardless of the box's real dimensions.
        /// </summary>
        public static Mesh Box()
        {
            if (s_Box != null) return s_Box;

            var mesh = new Mesh { name = "BenchBox" };

            // Six faces, four verts each: right, left, up, down, forward, back.
            var dirs = new[]
            {
                Vector3.right, Vector3.left, Vector3.up,
                Vector3.down, Vector3.forward, Vector3.back
            };

            var verts = new Vector3[24];
            var norms = new Vector3[24];
            var uvs = new Vector2[24];
            var tris = new int[36];

            for (int f = 0; f < 6; f++)
            {
                Vector3 n = dirs[f];
                // Any two axes perpendicular to the normal span the face.
                Vector3 u = new Vector3(n.y, n.z, n.x);
                Vector3 v = Vector3.Cross(n, u);

                int b = f * 4;
                verts[b + 0] = (n - u - v) * 0.5f;
                verts[b + 1] = (n + u - v) * 0.5f;
                verts[b + 2] = (n + u + v) * 0.5f;
                verts[b + 3] = (n - u + v) * 0.5f;

                uvs[b + 0] = new Vector2(0, 0);
                uvs[b + 1] = new Vector2(1, 0);
                uvs[b + 2] = new Vector2(1, 1);
                uvs[b + 3] = new Vector2(0, 1);

                for (int i = 0; i < 4; i++) norms[b + i] = n;

                int t = f * 6;
                tris[t + 0] = b + 0; tris[t + 1] = b + 2; tris[t + 2] = b + 1;
                tris[t + 3] = b + 0; tris[t + 4] = b + 3; tris[t + 5] = b + 2;
            }

            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();

            s_Box = mesh;
            return mesh;
        }

        /// <summary>
        /// Tessellated unit quad centred on the origin, in the XY plane.
        /// The ripple shader displaces vertices, so panels need real subdivision —
        /// 32x32 (2k triangles) is the sweet spot: smooth waves, negligible cost
        /// next to the fragment work, and only a handful of panels are on screen.
        /// </summary>
        public static Mesh Grid(int segments = 32)
        {
            if (segments == 32 && s_Grid32 != null)
                return s_Grid32;

            var mesh = new Mesh { name = $"BenchGrid{segments}" };

            int side = segments + 1;
            var verts = new Vector3[side * side];
            var uvs = new Vector2[side * side];
            var norms = new Vector3[side * side];
            var tris = new int[segments * segments * 6];

            for (int y = 0; y < side; y++)
            {
                for (int x = 0; x < side; x++)
                {
                    float u = x / (float)segments;
                    float v = y / (float)segments;
                    int i = y * side + x;

                    verts[i] = new Vector3(u - 0.5f, v - 0.5f, 0f);
                    uvs[i] = new Vector2(u, v);
                    norms[i] = -Vector3.forward;
                }
            }

            int t = 0;
            for (int y = 0; y < segments; y++)
            {
                for (int x = 0; x < segments; x++)
                {
                    int a = y * side + x;
                    int b = a + side;
                    tris[t++] = a; tris[t++] = b; tris[t++] = a + 1;
                    tris[t++] = a + 1; tris[t++] = b; tris[t++] = b + 1;
                }
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.normals = norms;
            mesh.triangles = tris;
            mesh.RecalculateBounds();

            if (segments == 32)
                s_Grid32 = mesh;

            return mesh;
        }
    }
}
