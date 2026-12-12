using System;
using System.Collections.Generic;

namespace Anatomy
{
    /// <summary>Pure topology selection; IDs stay aligned with collider triangles.</summary>
    public static class VisibleTriangles
    {
        public readonly struct Result
        {
            public readonly int[] Indices, Ids;
            public Result(int[] indices, int[] ids) { Indices = indices; Ids = ids; }
        }
        public static Result Build(int[] source, int[] triangleIds, bool[] hidden)
        {
            if (source.Length != triangleIds.Length * 3)
                throw new ArgumentException("Triangle identity map does not match the mesh.");
            var indices = new List<int>(source.Length);
            var ids = new List<int>(triangleIds.Length);
            for (int t = 0; t < triangleIds.Length; t++)
            {
                int id = triangleIds[t];
                if (id < 0 || id >= hidden.Length || hidden[id]) continue;
                indices.Add(source[t * 3]);
                indices.Add(source[t * 3 + 1]);
                indices.Add(source[t * 3 + 2]);
                ids.Add(id);
            }
            return new Result(indices.ToArray(), ids.ToArray());
        }
    }
}
