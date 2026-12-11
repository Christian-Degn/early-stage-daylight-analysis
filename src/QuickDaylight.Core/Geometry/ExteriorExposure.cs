using System.Numerics;

namespace QuickDaylight.Core.Geometry;

/// <summary>Finds faces that open onto the exterior of the simplified building. Glazing seals the shell.</summary>
public sealed class ExteriorExposure
{
    private const float Clearance = 0.002f;
    private readonly Face[] _faces;
    private readonly Face[] _ordered;
    private readonly Node? _root;

    public ExteriorExposure(IReadOnlyList<Surface> surfaces)
    {
        _faces = surfaces.Select((surface, index) => new Face(surface.Vertices, index)).ToArray();
        _ordered = _faces.Where(f => f.Normal != Vector3.Zero).ToArray();
        _root = _ordered.Length == 0 ? null : Build(0, _ordered.Length);
    }

    public bool IsExterior(int index, bool twoSided = false)
    {
        var face = _faces[index];
        return face.Normal != Vector3.Zero &&
            (Escapes(face, face.Normal) || (twoSided && Escapes(face, -face.Normal)));
    }

    private bool Escapes(Face face, Vector3 normal)
    {
        var tangent = Vector3.Normalize(Vector3.Cross(normal, Math.Abs(normal.Z) > 0.9f ? Vector3.UnitX : Vector3.UnitZ));
        var bitangent = Vector3.Cross(normal, tangent);
        var origin = face.Sample + Clearance * normal;

        // A single ray can escape through a small gap in an otherwise enclosed room.
        // Recesses, courtyards and overhangs need oblique rays as well as a face-normal ray.
        Span<Vector3> directions = [normal, normal + 2 * tangent, normal - 2 * tangent,
            normal + 2 * bitangent, normal - 2 * bitangent, normal + 5 * bitangent, normal - 5 * bitangent];
        var clear = 0;
        foreach (var direction in directions)
        {
            if (!Blocked(_root!, new Ray(origin, direction), face.Index) && ++clear == 2)
            {
                return true;
            }
        }

        return false;
    }

    private Node Build(int start, int count)
    {
        var min = _ordered[start].Min;
        var max = _ordered[start].Max;
        for (var i = start + 1; i < start + count; i++)
        {
            min = Vector3.Min(min, _ordered[i].Min);
            max = Vector3.Max(max, _ordered[i].Max);
        }

        if (count <= 8)
        {
            return new(min, max, start, count);
        }

        var size = max - min;
        var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        Array.Sort(_ordered, start, count, Comparer<Face>.Create((a, b) =>
            (a.Min[axis] + a.Max[axis]).CompareTo(b.Min[axis] + b.Max[axis])));
        var half = count / 2;
        return new(min, max, start, count, Build(start, half), Build(start + half, count - half));
    }

    private bool Blocked(Node node, Ray ray, int ignore)
    {
        if (!ray.Hits(node.Min, node.Max))
        {
            return false;
        }

        if (node.Left is { } left)
        {
            return Blocked(left, ray, ignore) || Blocked(node.Right!, ray, ignore);
        }

        for (var i = node.Start; i < node.Start + node.Count; i++)
        {
            var face = _ordered[i];
            if (face.Index != ignore && face.Blocks(ray))
            {
                return true;
            }
        }

        return false;
    }

    private sealed record Node(Vector3 Min, Vector3 Max, int Start, int Count, Node? Left = null, Node? Right = null);

    private readonly record struct Ray(Vector3 Origin, Vector3 Direction)
    {
        public bool Hits(Vector3 min, Vector3 max)
        {
            var near = 0f;
            var far = float.PositiveInfinity;
            for (var axis = 0; axis < 3; axis++)
            {
                var start = Origin[axis];
                var direction = Direction[axis];
                if (Math.Abs(direction) < 1e-7f)
                {
                    if (start < min[axis] || start > max[axis]) return false;
                    continue;
                }

                var a = (min[axis] - start) / direction;
                var b = (max[axis] - start) / direction;
                near = Math.Max(near, Math.Min(a, b));
                far = Math.Min(far, Math.Max(a, b));
                if (near > far) return false;
            }

            return true;
        }
    }

    private sealed class Face
    {
        private readonly Vector3 _origin;
        private readonly Vector2[] _outline;
        private readonly int _u;
        private readonly int _v;

        public Face(IReadOnlyList<Vector3> vertices, int index)
        {
            Index = index;
            _origin = vertices[0];
            Min = _origin;
            Max = _origin;
            var area = Vector3.Zero;
            var sum = Vector3.Zero;
            for (var i = 0; i < vertices.Count; i++)
            {
                var point = vertices[i];
                Min = Vector3.Min(Min, point);
                Max = Vector3.Max(Max, point);
                sum += point - _origin;
                area += Vector3.Cross(point - _origin, vertices[(i + 1) % vertices.Count] - _origin);
            }

            var absolute = Vector3.Abs(area);
            var drop = absolute.X >= absolute.Y && absolute.X >= absolute.Z ? 0 : absolute.Y >= absolute.Z ? 1 : 2;
            _u = (drop + 1) % 3;
            _v = (drop + 2) % 3;
            _outline = vertices.Select(Project).ToArray();
            Normal = area.LengthSquared() > 1e-12f ? Vector3.Normalize(area) : Vector3.Zero;
            Sample = _origin + sum / vertices.Count;
            if (!Contains(Sample))
            {
                for (var i = 1; i + 1 < vertices.Count; i++)
                {
                    var candidate = _origin + (vertices[i] - _origin + vertices[i + 1] - _origin) / 3;
                    if (!Contains(candidate)) continue;
                    Sample = candidate;
                    return;
                }

                Normal = Vector3.Zero;
            }
        }

        public int Index { get; }
        public Vector3 Min { get; }
        public Vector3 Max { get; }
        public Vector3 Normal { get; }
        public Vector3 Sample { get; }

        public bool Blocks(Ray ray)
        {
            var dot = Vector3.Dot(ray.Direction, Normal);
            if (Math.Abs(dot) < 1e-7f) return false;
            var depth = Vector3.Dot(_origin - ray.Origin, Normal) / dot;
            return depth > 1e-5f && Contains(ray.Origin + depth * ray.Direction);
        }

        private Vector2 Project(Vector3 point) => new(point[_u] - _origin[_u], point[_v] - _origin[_v]);

        private bool Contains(Vector3 point)
        {
            var p = Project(point);
            var inside = false;
            for (int i = 0, j = _outline.Length - 1; i < _outline.Length; j = i++)
            {
                var a = _outline[i];
                var b = _outline[j];
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y))
                {
                    inside = !inside;
                }
            }

            return inside;
        }
    }
}
