using System;
using System.Collections.Generic;
using System.Linq;

namespace Rebar.Core.Catalog
{
    /// <summary>Класс арматуры: актуальное обозначение, старое обозначение и ГОСТ.</summary>
    public sealed class RebarClass
    {
        public RebarClass(string name, string legacyName, string gost, string legacyGost)
        {
            Name = name;
            LegacyName = legacyName;
            Gost = gost;
            LegacyGost = legacyGost;
        }

        /// <summary>Обозначение по ГОСТ 34028-2016 (А400, А240, …).</summary>
        public string Name { get; }

        /// <summary>Обозначение по ГОСТ 5781-82 / 6727-80 (А-III, А-I, Вр-I).</summary>
        public string LegacyName { get; }

        public string Gost { get; }
        public string LegacyGost { get; }

        public string DisplayName(bool legacy) => legacy ? LegacyName : Name;
        public string DisplayGost(bool legacy) => legacy ? LegacyGost : Gost;

        public override string ToString() => Name;
    }

    /// <summary>Справочник классов и сортамента арматуры.</summary>
    public static class RebarCatalog
    {
        public static readonly IReadOnlyList<RebarClass> Classes = new[]
        {
            new RebarClass("А500С", "А-III", "ГОСТ 34028-2016", "ГОСТ 5781-82*"),
            new RebarClass("А400",  "А-III", "ГОСТ 34028-2016", "ГОСТ 5781-82*"),
            new RebarClass("А240",  "А-I",   "ГОСТ 34028-2016", "ГОСТ 5781-82*"),
            new RebarClass("В500С", "Вр-I",  "ГОСТ Р 52544-2006", "ГОСТ 6727-80"),
        };

        /// <summary>Масса 1 п.м., кг — значения из исходного макроса (совпадают с ГОСТ 5781).</summary>
        private static readonly SortedDictionary<int, double> MassPerMeter = new SortedDictionary<int, double>
        {
            [3] = 0.055, [4] = 0.099, [5] = 0.154, [6] = 0.222, [8] = 0.395,
            [10] = 0.617, [12] = 0.888, [14] = 1.208, [16] = 1.578, [18] = 1.998,
            [20] = 2.466, [22] = 2.984, [25] = 3.853, [28] = 4.834, [32] = 6.313,
            [36] = 7.990, [40] = 9.865,
        };

        public static IReadOnlyList<int> Diameters { get; } = MassPerMeter.Keys.ToList();

        public static bool IsKnownDiameter(int d) => MassPerMeter.ContainsKey(d);

        /// <summary>Масса 1 п.м. стержня, кг. Для нестандартного Ø — по формуле 0.00617·d².</summary>
        public static double MassPerMeterKg(int diameter)
        {
            if (MassPerMeter.TryGetValue(diameter, out var m)) return m;
            if (diameter <= 0) throw new ArgumentOutOfRangeException(nameof(diameter));
            return Math.Round(0.00617 * diameter * diameter, 3);
        }

        /// <summary>Поиск класса по актуальному или старому обозначению (латиница/кириллица, регистр не важен).</summary>
        public static RebarClass FindClass(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var key = Normalize(name);
            return Classes.FirstOrDefault(c => Normalize(c.Name) == key)
                ?? Classes.FirstOrDefault(c => Normalize(c.LegacyName) == key);
        }

        public static RebarClass Default => Classes[0];

        private static string Normalize(string s)
        {
            // А/A, В/B, С/C, Р/P — латиница и кириллица выглядят одинаково
            var chars = s.Trim().ToUpperInvariant()
                .Replace('A', 'А').Replace('B', 'В').Replace('C', 'С').Replace('P', 'Р')
                .Where(ch => ch != ' ' && ch != '-');
            return new string(chars.ToArray());
        }

        /// <summary>Типовые шаги раскладки (как в исходном макросе).</summary>
        public static readonly IReadOnlyList<string> Steps = new[]
        {
            "шаг 200", "шаг 150", "шаг 100", "шаг 200х200", "шаг 150х150", "шаг 100х100", "шаг 600х600",
        };

        /// <summary>Виды конструкций (как в исходном макросе).</summary>
        public static readonly IReadOnlyList<string> ConstructionTypes = new[]
        {
            "Колонна", "Стена", "Балка", "Плита", "Лестницы", "Свая", "Ростверк", "Фундаменты",
        };
    }
}
