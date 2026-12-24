using System;
using System.Collections.Generic;
using System.Linq;

namespace Rebar.Core.Shapes
{
    public sealed class ShapeParameter
    {
        public ShapeParameter(string key, string label, double defaultValue)
        {
            Key = key;
            Label = label;
            Default = defaultValue;
        }

        public string Key { get; }
        public string Label { get; }
        public double Default { get; }
    }

    public struct SketchPoint
    {
        public SketchPoint(double x, double y) { X = x; Y = y; }
        public double X { get; }
        public double Y { get; }
    }

    /// <summary>Результат расчёта детали: длина развёртки, участки и схема для эскиза.</summary>
    public sealed class ShapeResult
    {
        public double LengthMm { get; set; }
        /// <summary>Значения участков (по порядку отрезков ломаной), null — без подписи. Для эскиза на чертеже.</summary>
        public List<string> SegmentLabels { get; } = new List<string>();
        /// <summary>Обозначения участков («b1», «h/2», «Lст−60»), null — постоянный участок без обозначения.</summary>
        public List<string> SegmentNames { get; } = new List<string>();
        /// <summary>Расшифровка обозначений на эскизе, например «h = H − a1 − a2».</summary>
        public string Legend { get; set; }
        /// <summary>Ломаная эскиза в мм (схематично, для отрисовки в таблице или превью).</summary>
        public List<SketchPoint> Sketch { get; } = new List<SketchPoint>();
        public bool Closed { get; set; }
        public string Warning { get; set; }

        /// <summary>Подпись участка для превью: «b1 = 300», для постоянного участка — «25».</summary>
        public string DisplayLabel(int segment)
        {
            var value = segment < SegmentLabels.Count ? SegmentLabels[segment] : null;
            var name = segment < SegmentNames.Count ? SegmentNames[segment] : null;
            if (value == null) return name;
            return string.IsNullOrEmpty(name) ? value : name + " = " + value;
        }
    }

    public sealed class ShapeDefinition
    {
        private readonly Func<IReadOnlyDictionary<string, double>, ShapeResult> _compute;

        public ShapeDefinition(string id, string name, string formula, ShapeParameter[] parameters,
            Func<IReadOnlyDictionary<string, double>, ShapeResult> compute)
        {
            Id = id;
            Name = name;
            Formula = formula;
            Parameters = parameters;
            _compute = compute;
        }

        public string Id { get; }
        public string Name { get; }
        /// <summary>Формула длины, показывается пользователю.</summary>
        public string Formula { get; }
        public IReadOnlyList<ShapeParameter> Parameters { get; }

        public Dictionary<string, double> Defaults() => Parameters.ToDictionary(p => p.Key, p => p.Default);

        public ShapeResult Compute(IReadOnlyDictionary<string, double> values)
        {
            var full = Defaults();
            if (values != null)
                foreach (var kv in values)
                    full[kv.Key] = kv.Value;
            var r = _compute(full);
            r.LengthMm = Math.Round(r.LengthMm, 0, MidpointRounding.AwayFromZero);
            if (r.LengthMm <= 0 && r.Warning == null) r.Warning = "Длина получилась ≤ 0 — проверьте размеры.";
            return r;
        }

        public override string ToString() => Name;
    }

    /// <summary>
    /// Формы гнутых стержней. Формулы длины перенесены из исходного макроса (вкладка «Детали»);
    /// эскизы схематичны и служат для превью и ведомости деталей.
    /// </summary>
    public static class ShapeLibrary
    {
        private static string F(double v) => Math.Round(v, 0, MidpointRounding.AwayFromZero).ToString("0");

        /// <summary>Вершина ломаной; name/value описывают участок, который заканчивается в этой вершине.</summary>
        private static (double x, double y, string name, double? value) P(double x, double y, string name = null, double? value = null) =>
            (x, y, name, value);

        private static ShapeResult Polyline(double length, string legend, params (double x, double y, string name, double? value)[] pts)
        {
            var r = new ShapeResult { LengthMm = length, Legend = legend };
            for (var i = 0; i < pts.Length; i++)
            {
                r.Sketch.Add(new SketchPoint(pts[i].x, pts[i].y));
                if (i == 0) continue;
                r.SegmentLabels.Add(pts[i].value.HasValue ? F(pts[i].value.Value) : null);
                r.SegmentNames.Add(pts[i].name);
            }
            return r;
        }

        public static readonly IReadOnlyList<ShapeDefinition> All = new List<ShapeDefinition>
        {
            new ShapeDefinition("straight", "Прямой стержень", "L",
                new[] { new ShapeParameter("L", "Длина L, мм", 3000) },
                v => Polyline(v["L"], null, P(0, 0), P(v["L"], 0, "L", v["L"]))),

            // Исходник: CommandButton199/200 — c = √(b1² + h1²), L = 2(c + добавка) + 2c
            new ShapeDefinition("stirrup_diamond", "Хомут ромбический", "c = √(((b−a1−a2)/2)² + ((h−a3−a4)/2)²);  L = 2(c + доб) + 2c",
                new[]
                {
                    new ShapeParameter("b", "Сечение b, мм", 400),
                    new ShapeParameter("h", "Сечение h, мм", 400),
                    new ShapeParameter("zs1", "Защ. слой a1, мм", 40),
                    new ShapeParameter("zs2", "Защ. слой a2, мм", 40),
                    new ShapeParameter("zs3", "Защ. слой a3, мм", 40),
                    new ShapeParameter("zs4", "Защ. слой a4, мм", 40),
                    new ShapeParameter("add", "Добавка, мм", 100),
                },
                v =>
                {
                    var b1 = (v["b"] - v["zs1"] - v["zs2"]) / 2;
                    var h1 = (v["h"] - v["zs3"] - v["zs4"]) / 2;
                    var c = Math.Sqrt(b1 * b1 + h1 * h1);
                    var r = Polyline(2 * (c + v["add"]) + 2 * c,
                        "c — сторона ромба; доб — добавка",
                        P(b1, 0), P(2 * b1, h1, "c+доб", c + v["add"]), P(b1, 2 * h1, "c", c),
                        P(0, h1, "c+доб", c + v["add"]), P(b1, 0, "c", c));
                    r.Closed = true;
                    return r;
                }),

            // Новая форма (в исходнике её не было): прямоугольный хомут с добавкой на загибы
            new ShapeDefinition("stirrup_rect", "Хомут прямоугольный", "L = 2(b−2a) + 2(h−2a) + доб",
                new[]
                {
                    new ShapeParameter("b", "Сечение b, мм", 400),
                    new ShapeParameter("h", "Сечение h, мм", 400),
                    new ShapeParameter("zs", "Защ. слой a (до оси), мм", 40),
                    new ShapeParameter("add", "Добавка на загибы, мм", 150),
                },
                v =>
                {
                    var bw = v["b"] - 2 * v["zs"];
                    var hw = v["h"] - 2 * v["zs"];
                    var r = Polyline(2 * bw + 2 * hw + v["add"],
                        "доб — добавка на загибы, в эскизе не показана",
                        P(0, 0), P(bw, 0, "b−2a", bw), P(bw, hw, "h−2a", hw), P(0, hw), P(0, 0));
                    r.Closed = true;
                    return r;
                }),

            // Исходник: CommandButton205/206, 226/227 — L = 25 + 50 + (H − a1 − a2) + 25 + 50
            new ShapeDefinition("pin", "Шпилька", "L = 150 + (H − a1 − a2)",
                new[]
                {
                    new ShapeParameter("H", "Толщина H, мм", 300),
                    new ShapeParameter("zs1", "Защ. слой a1, мм", 30),
                    new ShapeParameter("zs2", "Защ. слой a2, мм", 30),
                },
                v =>
                {
                    var h = v["H"] - v["zs1"] - v["zs2"];
                    return Polyline(150 + h, "h = H − a1 − a2",
                        P(50, 25), P(50, 0, null, 25), P(0, 0, null, 50), P(0, h, "h", h), P(50, h, null, 50), P(50, h - 25, null, 25));
                }),

            // Исходник: CommandButton202/203 — L = 150 + (H − a1 − a2) + 2·Lк
            new ShapeDefinition("pin_anchor", "Шпилька с анкеровкой", "L = 150 + (H − a1 − a2) + 2·Lк",
                new[]
                {
                    new ShapeParameter("H", "Толщина H, мм", 300),
                    new ShapeParameter("zs1", "Защ. слой a1, мм", 30),
                    new ShapeParameter("zs2", "Защ. слой a2, мм", 30),
                    new ShapeParameter("LK", "Анкеровка Lк, мм", 200),
                },
                v =>
                {
                    var h = v["H"] - v["zs1"] - v["zs2"];
                    var body = h + 2 * v["LK"];
                    return Polyline(150 + body, "h = H − a1 − a2",
                        P(50, 25), P(50, 0, null, 25), P(0, 0, null, 50), P(0, body, "h+2Lк", body), P(50, body, null, 50), P(50, body - 25, null, 25));
                }),

            // Исходник (CommandButton214/215) считал L = h + 650, т.е. высоту один раз.
            // Исправлено: две стойки полной высоты h, лапки 2×250, верх 150 → L = 2h + 650.
            new ShapeDefinition("frog", "Лягушка (фиксатор)", "L = 2h + 650",
                new[]
                {
                    new ShapeParameter("H", "Толщина H, мм", 300),
                    new ShapeParameter("zs1", "Защ. слой низ a1, мм", 30),
                    new ShapeParameter("zs2", "Защ. слой верх a2, мм", 30),
                    new ShapeParameter("d1", "Ø стержня d1, мм", 12),
                    new ShapeParameter("d2", "Ø стержня d2, мм", 12),
                    new ShapeParameter("d3", "Ø стержня d3, мм", 12),
                    new ShapeParameter("d4", "Ø стержня d4, мм", 12),
                },
                v =>
                {
                    var h = v["H"] - v["zs1"] - v["zs2"] - v["d1"] - v["d2"] - v["d3"] - v["d4"];
                    return Polyline(2 * h + 650, "h = H − a1 − a2 − d1 − d2 − d3 − d4",
                        P(0, 0), P(250, 0, "лапка", 250), P(250, h, "h", h), P(400, h, "верх", 150),
                        P(400, 0, "h", h), P(650, 0, "лапка", 250));
                }),

            // Исходник: CommandButton208/209 — L = b + H
            new ShapeDefinition("g", "Г-образный стержень", "L = a + b",
                new[]
                {
                    new ShapeParameter("a", "Участок a, мм", 1000),
                    new ShapeParameter("b", "Участок b, мм", 300),
                },
                v => Polyline(v["a"] + v["b"], null, P(0, v["b"]), P(0, 0, "b", v["b"]), P(v["a"], 0, "a", v["a"]))),

            // Исходник: CommandButton211/212 — L = b1 + H + b2
            new ShapeDefinition("p", "П-образный стержень", "L = b1 + H + b2",
                new[]
                {
                    new ShapeParameter("b1", "Участок b1, мм", 300),
                    new ShapeParameter("H", "Участок H, мм", 600),
                    new ShapeParameter("b2", "Участок b2, мм", 300),
                },
                v => Polyline(v["b1"] + v["H"] + v["b2"], null,
                    P(0, 0), P(0, v["b1"], "b1", v["b1"]), P(v["H"], v["b1"], "H", v["H"]), P(v["H"], v["b1"] - v["b2"], "b2", v["b2"]))),

            // Исходник: CommandButton220/221 — L = Lан1 + Lан2 + 2(H − a1 − a2) + (Lст − 60)
            new ShapeDefinition("u_anchor", "Скоба с анкерами", "L = Lан1 + Lан2 + 2(H − a1 − a2) + (Lст − 60)",
                new[]
                {
                    new ShapeParameter("Lstup", "Ширина Lст, мм", 300),
                    new ShapeParameter("H", "Высота H, мм", 400),
                    new ShapeParameter("zs1", "Защ. слой a1, мм", 30),
                    new ShapeParameter("zs2", "Защ. слой a2, мм", 30),
                    new ShapeParameter("Lank1", "Анкеровка Lан1, мм", 400),
                    new ShapeParameter("Lank2", "Анкеровка Lан2, мм", 400),
                },
                v =>
                {
                    var h = v["H"] - v["zs1"] - v["zs2"];
                    var w = v["Lstup"] - 60;
                    var a1 = v["Lank1"];
                    var a2 = v["Lank2"];
                    return Polyline(a1 + a2 + 2 * h + w, "h = H − a1 − a2",
                        P(0, h), P(a1, h, "Lан1", a1), P(a1, 0, "h", h), P(a1 + w, 0, "Lст−60", w),
                        P(a1 + w, h, "h", h), P(a1 + w + a2, h, "Lан2", a2));
                }),

            // Исходник: CommandButton229/230 — L = 25 + 3(H − a1 − a2) + 25
            new ShapeDefinition("z3", "Скоба Z (три ветви)", "L = 3(H − a1 − a2) + 50",
                new[]
                {
                    new ShapeParameter("H", "Высота H, мм", 300),
                    new ShapeParameter("zs1", "Защ. слой a1, мм", 30),
                    new ShapeParameter("zs2", "Защ. слой a2, мм", 30),
                },
                v =>
                {
                    var h = v["H"] - v["zs1"] - v["zs2"];
                    var w = h * 0.5;
                    return Polyline(3 * h + 50, "h = H − a1 − a2",
                        P(-25, h), P(0, h, null, 25), P(0, 0, "h", h), P(w, h, "h", h), P(w, 0, "h", h), P(w + 25, 0, null, 25));
                }),

            // Исходник: CommandButton223/224 — L = (H − a)·8 + 6000 (7×400 = 2800, хвост 3000)
            new ShapeDefinition("snake", "Змейка (7×400)", "L = 8(H − a) + 6000",
                new[]
                {
                    new ShapeParameter("H", "Высота H, мм", 300),
                    new ShapeParameter("zs1", "Защ. слой a, мм", 30),
                },
                v =>
                {
                    var h = v["H"] - v["zs1"];
                    var pts = new List<(double x, double y, string name, double? value)> { P(-100, 0), P(0, 0, null, 100) };
                    for (var i = 0; i < 8; i++)
                        pts.Add(P(200 + i * 200.0, i % 2 == 0 ? h : 0, i == 0 ? "h" : null, i == 0 ? h : (double?)null));
                    return Polyline(8 * h + 6000, "h = H − a;  шаг 7×400 = 2800", pts.ToArray());
                }),
        };

        public static ShapeDefinition Find(string id) => All.FirstOrDefault(s => s.Id == id);

        /// <summary>Расход фиксаторов (лягушек) на 1 м² по шагу установки — из исходника (ComboBox12).</summary>
        public static readonly IReadOnlyDictionary<string, int> SupportsPerSquareMeter = new Dictionary<string, int>
        {
            ["600x600"] = 4,
            ["400x400"] = 9,
            ["300x300"] = 14,
            ["200x200"] = 25,
        };
    }
}
