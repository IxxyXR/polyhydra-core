using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Polyhydra.Core
{
    public partial class PolyMesh
    {
        /// <summary>
        /// Round the edges of a closed convex mesh with cylindrical strips and spherical corners.
        /// The inset face planes must meet at one point per corner (including all Platonic solids).
        /// </summary>
        public PolyMesh FilletEdges(OpParams o)
        {
            var width = Mathf.Clamp(o.OriginalParamA, 0f, .4999f);
            var segments = Mathf.Clamp(Mathf.RoundToInt(o.OriginalParamB), 1, 16);
            if (width == 0f || Faces.Count == 0) return Duplicate();
            if (Halfedges.Any(edge => edge.Pair == null))
            {
                Debug.LogWarning("[PolyhydraFilletEdges] FilletEdges requires a closed mesh.");
                return Duplicate();
            }

            // Moving each face inward by one unit moves its corner along this vector.
            // A ball centred at the inset corner is tangent to every original face.
            var normals = Faces.ToDictionary(face => face, face => face.Normal);
            var offsets = new Dictionary<Vertex, Vector3>();
            foreach (var vertex in Vertices)
            {
                var faces = vertex.GetVertexFaces();
                if (!TryGetFilletOffset(faces, normals, out var offset))
                {
                    Debug.LogWarning("[PolyhydraFilletEdges] The inset planes do not meet at a corner.");
                    return Duplicate();
                }
                offsets.Add(vertex, offset);
            }

            // Express width as a fraction of the radius at which the shortest inset edge vanishes.
            var maxRadius = float.PositiveInfinity;
            foreach (var edge in Halfedges)
            {
                var direction = edge.Vector;
                float contraction = Vector3.Dot(offsets[edge.Vertex] - offsets[edge.Prev.Vertex], direction);
                if (contraction > 0f) maxRadius = Mathf.Min(maxRadius, direction.sqrMagnitude / contraction);
            }
            if (float.IsInfinity(maxRadius)) return Duplicate();
            float radius = width * maxRadius;

            var points = new List<Vector3>();
            var facesOut = new List<List<int>>();
            var roles = new List<Roles>();
            var profiles = new Dictionary<Halfedge, int[]>();

            int AddPoint(Vector3 point)
            {
                points.Add(point);
                return points.Count - 1;
            }

            void AddFace(List<int> indices, Roles role)
            {
                facesOut.Add(indices);
                roles.Add(role);
            }

            foreach (var vertex in Vertices)
            {
                var center = vertex.Position - radius * offsets[vertex];
                var edges = vertex.Halfedges;
                var boundary = new List<int>(edges.Count * segments);
                foreach (var edge in edges)
                {
                    var arc = new int[segments + 1];
                    profiles.Add(edge, arc);
                    for (int i = 0; i < segments; i++)
                    {
                        var normal = Vector3.Slerp(normals[edge.Face], normals[edge.Pair.Face], (float)i / segments);
                        arc[i] = AddPoint(center + radius * normal);
                        boundary.Add(arc[i]);
                    }
                }
                foreach (var edge in edges)
                {
                    profiles[edge][segments] = profiles[edge.Pair.Prev][0];
                }

                // Share the oriented perimeter with both the spherical cap and the edge strips.
                var pole = offsets[vertex].normalized;
                if (Vector3.Dot(Vector3.Cross(points[boundary[0]] - center, points[boundary[1]] - center), pole) < 0f)
                    boundary.Reverse();
                if (segments == 1)
                {
                    AddFace(boundary, Roles.NewAlt);
                    continue;
                }

                var outer = boundary;
                int rings = (segments + 1) / 2;
                for (int ring = rings - 1; ring > 0; ring--)
                {
                    var inner = new List<int>(boundary.Count);
                    foreach (int point in boundary)
                    {
                        var direction = (points[point] - center) / radius;
                        var normal = Vector3.Slerp(pole, direction, (float)ring / rings);
                        inner.Add(AddPoint(center + radius * normal));
                    }
                    for (int i = 0; i < outer.Count; i++)
                    {
                        int next = (i + 1) % outer.Count;
                        AddFace(new List<int> { outer[i], outer[next], inner[next], inner[i] }, Roles.NewAlt);
                    }
                    outer = inner;
                }
                int poleIndex = AddPoint(center + radius * pole);
                for (int i = 0; i < outer.Count; i++)
                    AddFace(new List<int> { outer[i], outer[(i + 1) % outer.Count], poleIndex }, Roles.NewAlt);
            }

            foreach (var face in Faces)
                AddFace(face.GetHalfedges().Select(edge => profiles[edge][0]).ToList(), Roles.Existing);

            var visited = new HashSet<Halfedge>();
            foreach (var edge in Halfedges)
            {
                if (visited.Contains(edge.Pair)) continue;
                visited.Add(edge);
                var end = profiles[edge];
                var start = profiles[edge.Pair];
                for (int i = 0; i < segments; i++)
                {
                    int j = segments - i;
                    AddFace(new List<int> { end[i], start[j], start[j - 1], end[i + 1] }, Roles.New);
                }
            }

            return new PolyMesh(points, facesOut, roles, Enumerable.Repeat(Roles.New, points.Count).ToList());
        }

        private static bool TryGetFilletOffset(List<Face> faces, Dictionary<Face, Vector3> normals, out Vector3 offset)
        {
            offset = Vector3.zero;
            if (faces.Count < 3) return false;
            var first = normals[faces[0]];
            var second = normals[faces[1]];
            for (int i = 2; i < faces.Count; i++)
            {
                // Equal distance from the three face planes requires dot(offset, normal) = 1.
                var axis = Vector3.Cross(second - first, normals[faces[i]] - first);
                float distance = Vector3.Dot(axis, first);
                if (Mathf.Abs(distance) < 1e-6f) continue;
                offset = axis / distance;
                foreach (var face in faces)
                    if (Mathf.Abs(Vector3.Dot(offset, normals[face]) - 1f) > .001f) return false;
                return true;
            }
            return false;
        }
    }
}
