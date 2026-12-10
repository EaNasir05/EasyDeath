using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace JulesTools.Core
{
    /// <summary>One run of points from a path: open (a stroke with square caps) or closed.</summary>
    internal sealed class JtSubpath
    {
        public readonly List<Vector2> Points = new();
        public bool Closed;
    }

    /// <summary>A path of the charte, filled (even-odd) or stroked (2 units, square caps, mitred joins).</summary>
    internal sealed class JtShape
    {
        public readonly List<JtSubpath> Subpaths;
        public readonly bool Filled;

        public JtShape(string pathData, bool filled)
        {
            Subpaths = JtVector.Parse(pathData);
            Filled = filled;
        }
    }

    /// <summary>
    /// The symbol and the icon set of the charte graphique v1.0, kept as their SVG path data and drawn
    /// with Painter2D: sharp at every size and every display scale, with no texture to ship.
    /// </summary>
    internal static class JtVector
    {
        public const float IconViewBox = 16f;
        public const float SymbolViewBox = 30f;
        private const float StrokeWidth = 2f;

        private const string SymbolPath = "M10 0H20V10H30V20H20V30H10V20H0V10H10ZM3 15L6.5 12V18ZM27 15L23.5 12V18ZM15 3L12 6.5H18ZM15 27L12 23.5H18Z";
        private const string SimplifiedSymbolPath = "M10 0H20V10H30V20H20V30H10V20H0V10H10Z";

        public static readonly JtShape[] Symbol = { new(SymbolPath, true) };
        public static readonly JtShape[] SimplifiedSymbol = { new(SimplifiedSymbolPath, true) };

        // 16 px grid, 2 px stroke, square caps, no curves (charte graphique v1.0, pictograms).
        private static readonly Dictionary<JtIconKind, JtShape[]> Icons = new()
        {
            [JtIconKind.Folder] = new[] { Stroke("M2.5 4H6.5L8 5.5H13.5V12.5H2.5Z") },
            [JtIconKind.Settings] = new[] { Stroke("M2.5 5H13.5M2.5 11H13.5"), Fill("M8.5 3H11.5V7H8.5Z"), Fill("M4.5 9H7.5V13H4.5Z") },
            [JtIconKind.Search] = new[] { Stroke("M3 3H10V10H3Z"), Stroke("M10.5 10.5L13 13") },
            [JtIconKind.Error] = new[] { Stroke("M3 3H13V13H3Z"), Stroke("M6 6L10 10M10 6L6 10") },
            [JtIconKind.Info] = new[] { Stroke("M3 3H13V13H3Z"), Fill("M7 4.8H9V6.4H7Z"), Stroke("M8 8.2V11") },
            [JtIconKind.Check] = new[] { Stroke("M3.5 8.5L6.5 11.5L12.5 4.5") },
            [JtIconKind.Close] = new[] { Stroke("M4 4L12 12M12 4L4 12") },
            [JtIconKind.External] = new[] { Stroke("M4.5 11.5L11.5 4.5M6 4.5H11.5V10") },
            [JtIconKind.Play] = new[] { Fill("M4.5 2.5L13 8L4.5 13.5Z") },
            [JtIconKind.Warning] = new[] { Stroke("M8 2.5L14 13H2Z"), Stroke("M8 7V9"), Fill("M7 10.6H9V12H7Z") },
            [JtIconKind.Add] = new[] { Stroke("M8 3.5V12.5M3.5 8H12.5") },
            [JtIconKind.Download] = new[] { Stroke("M8 3V12M4 8.5L8 12.5L12 8.5") },
        };

        public static JtShape[] Icon(JtIconKind kind)
        {
            return Icons.TryGetValue(kind, out var shapes) ? shapes : Array.Empty<JtShape>();
        }

        /// <summary>Draws shapes centred in <paramref name="rect"/>, scaled from a square view box.</summary>
        public static void Draw(Painter2D painter, IReadOnlyList<JtShape> shapes, Rect rect, float viewBox, Color color)
        {
            float scale = Mathf.Min(rect.width, rect.height) / viewBox;
            if (scale <= 0f || shapes.Count == 0)
                return;

            Vector2 origin = rect.center - new Vector2(viewBox, viewBox) * (scale * 0.5f);

            foreach (var shape in shapes)
            {
                painter.BeginPath();

                foreach (var subpath in shape.Subpaths)
                {
                    var points = subpath.Points;
                    if (points.Count < 2)
                        continue;

                    Vector2 first = points[0];
                    Vector2 last = points[points.Count - 1];

                    // Painter2D has no square cap: extend open strokes by half their width instead.
                    if (!shape.Filled && !subpath.Closed)
                    {
                        first += (points[0] - points[1]).normalized * (StrokeWidth * 0.5f);
                        last += (points[points.Count - 1] - points[points.Count - 2]).normalized * (StrokeWidth * 0.5f);
                    }

                    painter.MoveTo(origin + first * scale);
                    for (int index = 1; index < points.Count - 1; index++)
                        painter.LineTo(origin + points[index] * scale);
                    painter.LineTo(origin + last * scale);

                    if (subpath.Closed)
                        painter.ClosePath();
                }

                if (shape.Filled)
                {
                    painter.fillColor = color;
                    painter.Fill(FillRule.OddEven);
                }
                else
                {
                    painter.strokeColor = color;
                    painter.lineWidth = StrokeWidth * scale;
                    painter.lineJoin = LineJoin.Miter;
                    painter.lineCap = LineCap.Butt;
                    painter.Stroke();
                }
            }
        }

        /// <summary>The simplified symbol (the cross alone) as a small texture, for window tabs.</summary>
        public static Texture2D RasterizeSymbol(int size, Color color)
        {
            const int samples = 4;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "JulesTools Symbol",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int inside = 0;
                    for (int sy = 0; sy < samples; sy++)
                    {
                        for (int sx = 0; sx < samples; sx++)
                        {
                            float u = (x + (sx + 0.5f) / samples) / size * SymbolViewBox;
                            float v = (y + (sy + 0.5f) / samples) / size * SymbolViewBox;
                            bool verticalArm = u >= 10f && u <= 20f;
                            bool horizontalArm = v >= 10f && v <= 20f;
                            if (verticalArm || horizontalArm)
                                inside++;
                        }
                    }

                    pixels[y * size + x] = new Color(color.r, color.g, color.b, color.a * inside / (samples * samples));
                }
            }

            texture.SetPixels(pixels);
            texture.Apply(false, false);
            return texture;
        }

        /// <summary>
        /// Any shapes as a small texture (window tabs take a texture, not a painter): 4 x 4 samples a pixel,
        /// fills even-odd, strokes 2 units wide with square ends on every segment, which gives mitred right angles.
        /// </summary>
        public static Texture2D Rasterize(IReadOnlyList<JtShape> shapes, float viewBox, int size, Color color, string textureName)
        {
            const int samples = 4;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = textureName,
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int inside = 0;
                    for (int sy = 0; sy < samples; sy++)
                    {
                        for (int sx = 0; sx < samples; sx++)
                        {
                            // Texture rows go up, view box rows go down.
                            var point = new Vector2(
                                (x + (sx + 0.5f) / samples) / size * viewBox,
                                (size - y - (sy + 0.5f) / samples) / size * viewBox);

                            if (Covers(shapes, point))
                                inside++;
                        }
                    }

                    pixels[y * size + x] = new Color(color.r, color.g, color.b, color.a * inside / (samples * samples));
                }
            }

            texture.SetPixels(pixels);
            texture.Apply(false, false);
            return texture;
        }

        internal static bool Covers(IReadOnlyList<JtShape> shapes, Vector2 point)
        {
            foreach (var shape in shapes)
            {
                if (shape.Filled ? FillContains(shape, point) : StrokeContains(shape, point))
                    return true;
            }

            return false;
        }

        private static bool FillContains(JtShape shape, Vector2 point)
        {
            // Even-odd over every run of the shape, each one closed.
            bool inside = false;
            foreach (var subpath in shape.Subpaths)
            {
                var points = subpath.Points;
                for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
                {
                    var a = points[i];
                    var b = points[j];
                    if ((a.y > point.y) != (b.y > point.y) && point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                        inside = !inside;
                }
            }

            return inside;
        }

        private static bool StrokeContains(JtShape shape, Vector2 point)
        {
            const float half = StrokeWidth * 0.5f;

            foreach (var subpath in shape.Subpaths)
            {
                var points = subpath.Points;
                int segments = subpath.Closed ? points.Count : points.Count - 1;
                for (int index = 0; index < segments; index++)
                {
                    var a = points[index];
                    var b = points[(index + 1) % points.Count];
                    var along = b - a;
                    float length = along.magnitude;
                    if (length < 0.0001f)
                        continue;

                    var direction = along / length;
                    var offset = point - a;
                    float t = Vector2.Dot(offset, direction);
                    float d = Mathf.Abs(offset.x * direction.y - offset.y * direction.x);
                    if (t >= -half && t <= length + half && d <= half)
                        return true;
                }
            }

            return false;
        }

        /// <summary>Parses the absolute M, L, H, V and Z commands that the charte's paths use.</summary>
        public static List<JtSubpath> Parse(string pathData)
        {
            if (pathData == null)
                throw new ArgumentNullException(nameof(pathData));

            var subpaths = new List<JtSubpath>();
            JtSubpath current = null;
            Vector2 pen = Vector2.zero;
            Vector2 start = Vector2.zero;
            char command = '\0';
            int position = 0;

            while (true)
            {
                SkipSeparators(pathData, ref position);
                if (position >= pathData.Length)
                    break;

                char character = pathData[position];
                if (char.IsLetter(character))
                {
                    position++;
                    command = character;

                    if (command == 'Z')
                    {
                        if (current != null)
                            current.Closed = true;
                        current = null;
                        pen = start;
                    }

                    continue;
                }

                switch (command)
                {
                    case 'M':
                        pen = new Vector2(ReadNumber(pathData, ref position), ReadNumber(pathData, ref position));
                        start = pen;
                        current = new JtSubpath();
                        current.Points.Add(pen);
                        subpaths.Add(current);
                        command = 'L'; // Further pairs after a move are lines.
                        break;
                    case 'L':
                        pen = new Vector2(ReadNumber(pathData, ref position), ReadNumber(pathData, ref position));
                        Append(subpaths, ref current, ref start, pen);
                        break;
                    case 'H':
                        pen = new Vector2(ReadNumber(pathData, ref position), pen.y);
                        Append(subpaths, ref current, ref start, pen);
                        break;
                    case 'V':
                        pen = new Vector2(pen.x, ReadNumber(pathData, ref position));
                        Append(subpaths, ref current, ref start, pen);
                        break;
                    default:
                        throw new FormatException($"Unsupported path command '{command}' in \"{pathData}\".");
                }
            }

            return subpaths;
        }

        private static void Append(List<JtSubpath> subpaths, ref JtSubpath current, ref Vector2 start, Vector2 point)
        {
            if (current == null)
            {
                // A drawing command right after Z starts a new run from the closing point.
                current = new JtSubpath();
                current.Points.Add(start);
                subpaths.Add(current);
            }

            current.Points.Add(point);
        }

        private static void SkipSeparators(string text, ref int position)
        {
            while (position < text.Length && (char.IsWhiteSpace(text[position]) || text[position] == ','))
                position++;
        }

        private static float ReadNumber(string text, ref int position)
        {
            SkipSeparators(text, ref position);
            int begin = position;

            if (position < text.Length && (text[position] == '-' || text[position] == '+'))
                position++;

            bool seenDot = false;
            while (position < text.Length)
            {
                char character = text[position];
                if (char.IsDigit(character))
                {
                    position++;
                }
                else if (character == '.' && !seenDot)
                {
                    seenDot = true;
                    position++;
                }
                else
                {
                    break;
                }
            }

            if (position == begin)
                throw new FormatException($"Number expected at {begin} in \"{text}\".");

            return float.Parse(text.Substring(begin, position - begin), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static JtShape Stroke(string pathData) => new(pathData, false);

        private static JtShape Fill(string pathData) => new(pathData, true);
    }
}
