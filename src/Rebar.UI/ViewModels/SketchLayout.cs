using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Rebar.Core.Shapes;

namespace Rebar.UI.ViewModels
{
    /// <summary>Подпись участка на эскизе (координаты холста превью).</summary>
    public sealed class SketchLabel
    {
        public string Text { get; set; }
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        /// <summary>Постоянный участок (25, 50…) — подпись бледнее.</summary>
        public bool IsConstant { get; set; }
    }

    /// <summary>
    /// Раскладка эскиза детали на холсте фиксированного размера: ломаная вписывается с полями,
    /// подписи ставятся у середин участков с внешней стороны фигуры.
    /// </summary>
    public static class SketchLayout
    {
        public const double Width = 340;
        public const double Height = 170;
        private const double MarginX = 58;
        private const double MarginY = 22;
        private const double CharWidth = 6.3;
        private const double TextHeight = 14;

        public static (Geometry geometry, List<SketchLabel> labels) Build(ShapeResult r)
        {
            var labels = new List<SketchLabel>();
            if (r == null || r.Sketch.Count < 2) return (Geometry.Empty, labels);

            var minX = r.Sketch.Min(p => p.X);
            var maxX = r.Sketch.Max(p => p.X);
            var minY = r.Sketch.Min(p => p.Y);
            var maxY = r.Sketch.Max(p => p.Y);
            var w = maxX - minX;
            var h = maxY - minY;

            const double eps = 1e-6;
            double k;
            if (w < eps && h < eps) k = 1;
            else if (h < eps) k = (Width - 2 * MarginX) / w;
            else if (w < eps) k = (Height - 2 * MarginY) / h;
            else k = Math.Min((Width - 2 * MarginX) / w, (Height - 2 * MarginY) / h);

            var ox = (Width - w * k) / 2;
            var oy = (Height - h * k) / 2;
            Point Map(SketchPoint p) => new Point(ox + (p.X - minX) * k, Height - (oy + (p.Y - minY) * k));

            var pts = r.Sketch.Select(Map).ToList();
            var fig = new PathFigure { StartPoint = pts[0], IsClosed = r.Closed };
            foreach (var p in pts.Skip(1)) fig.Segments.Add(new LineSegment(p, true));
            var geometry = new PathGeometry(new[] { fig });
            geometry.Freeze();

            var center = new Point(Width / 2, Height / 2);
            for (var i = 0; i + 1 < pts.Count; i++)
            {
                var text = r.DisplayLabel(i);
                if (string.IsNullOrEmpty(text)) continue;

                var a = pts[i];
                var b = pts[i + 1];
                var dir = b - a;
                if (dir.Length < 1) continue;
                var isConstant = i >= r.SegmentNames.Count || string.IsNullOrEmpty(r.SegmentNames[i]);
                // короткие постоянные участки (крюки 25/50) не подписываем, если на них нет места
                if (isConstant && dir.Length < 12) continue;

                var normal = new Vector(-dir.Y, dir.X);
                normal.Normalize();
                var outward = a + dir / 2 - center;
                if (outward.Length < 1) outward = new Vector(0, -1); // середина в центре фигуры — подпись сверху
                if (normal * outward < 0) normal = -normal;

                var tw = text.Length * CharWidth + 6;

                // Варианты: снаружи у середины, затем ближе к концам, затем с другой стороны.
                // Берём первый, который не задевает линии эскиза и уже поставленные подписи.
                Rect? chosen = null;
                Rect first = default;
                foreach (var side in new[] { normal, -normal })
                foreach (var t in new[] { 0.5, 0.3, 0.7, 0.15, 0.85 })
                {
                    if (chosen != null) break;
                    var clearance = 4 + Math.Abs(side.X) * tw / 2 + Math.Abs(side.Y) * TextHeight / 2;
                    var anchor = a + dir * t + side * clearance;
                    var rect = new Rect(
                        Clamp(anchor.X - tw / 2, 0, Width - tw),
                        Clamp(anchor.Y - TextHeight / 2, 0, Height - TextHeight),
                        tw, TextHeight);
                    if (first == default(Rect)) first = rect;
                    if (HitsLines(rect, pts, r.Closed) || labels.Any(l => Overlaps(rect, l))) continue;
                    chosen = rect;
                    break;
                }
                if (chosen == null && isConstant) continue; // постоянный участок без места — без подписи
                var place = chosen ?? first;

                labels.Add(new SketchLabel
                {
                    Text = text,
                    Width = tw,
                    Left = place.X,
                    Top = place.Y,
                    IsConstant = isConstant,
                });
            }
            return (geometry, labels);
        }

        private static bool Overlaps(Rect rect, SketchLabel l)
        {
            var other = new Rect(l.Left, l.Top, l.Width, TextHeight);
            other.Inflate(2, 0);
            return rect.IntersectsWith(other);
        }

        /// <summary>Пересекает ли прямоугольник подписи какой-либо отрезок эскиза (проверка по точкам вдоль отрезков).</summary>
        private static bool HitsLines(Rect rect, IList<Point> pts, bool closed)
        {
            var box = rect;
            box.Inflate(1.5, 1.5);
            var count = closed ? pts.Count : pts.Count - 1;
            for (var i = 0; i < count; i++)
            {
                var a = pts[i];
                var b = pts[(i + 1) % pts.Count];
                var steps = Math.Max(2, (int)((b - a).Length / 2));
                for (var s = 0; s <= steps; s++)
                    if (box.Contains(a + (b - a) * ((double)s / steps))) return true;
            }
            return false;
        }

        private static double Clamp(double v, double min, double max) => max < min ? min : Math.Max(min, Math.Min(max, v));
    }
}
