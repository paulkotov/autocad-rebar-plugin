using System.Collections.Generic;
using System.Linq;
using Rebar.Core.Catalog;
using Rebar.Core.Model;

namespace Rebar.Core.Calc
{
    /// <summary>Группа колонок «Арматура класса …» ведомости расхода стали.</summary>
    public sealed class SteelClassGroup
    {
        public string ClassName { get; set; }
        public string Gost { get; set; }
        public List<int> Diameters { get; set; } = new List<int>();
    }

    public sealed class SteelSummaryRow
    {
        public string MarkName { get; set; }
        /// <summary>Масса по (класс, Ø), кг.</summary>
        public Dictionary<(string cls, int d), double> Masses { get; } = new Dictionary<(string, int), double>();
        public Dictionary<string, double> ClassTotals { get; } = new Dictionary<string, double>();
        public double Total { get; set; }

        public double Get(string cls, int d) => Masses.TryGetValue((cls, d), out var v) ? v : 0;
    }

    /// <summary>Ведомость расхода стали, кг: строки — марки, колонки — класс → диаметры → итого.</summary>
    public sealed class SteelSummary
    {
        public List<SteelClassGroup> Groups { get; } = new List<SteelClassGroup>();
        public List<SteelSummaryRow> Rows { get; } = new List<SteelSummaryRow>();

        public static SteelSummary Build(IEnumerable<Mark> marks, bool legacyNames)
        {
            var result = new SteelSummary();
            var markList = marks.ToList();

            // Порядок классов — как в справочнике; при старых обозначениях А500С и А400 сливаются в А-III.
            var classOrder = RebarCatalog.Classes.Select(c => c.DisplayName(legacyNames)).Distinct().ToList();

            IEnumerable<(string cls, int d, double mass)> Items(Mark m)
            {
                foreach (var p in m.Positions)
                {
                    var cls = (RebarCatalog.FindClass(p.ClassName) ?? RebarCatalog.Default).DisplayName(legacyNames);
                    if (p.Kind == PositionKind.Mesh)
                    {
                        var m1 = RebarCatalog.MassPerMeterKg(p.Diameter) * SpecCalculator.MeshLinearMeters(p.AreaM2, p.StepMm);
                        var m2 = RebarCatalog.MassPerMeterKg(p.Diameter2) * SpecCalculator.MeshLinearMeters(p.AreaM2, p.Step2Mm);
                        yield return (cls, p.Diameter, m1);
                        yield return (cls, p.Diameter2, m2);
                    }
                    else
                    {
                        yield return (cls, p.Diameter, p.TotalMass);
                    }
                }
            }

            var all = markList.SelectMany(m => Items(m).Select(i => (mark: m, i.cls, i.d, i.mass))).ToList();

            foreach (var cls in classOrder)
            {
                var ds = all.Where(x => x.cls == cls).Select(x => x.d).Distinct().OrderBy(d => d).ToList();
                if (ds.Count == 0) continue;
                var gost = RebarCatalog.Classes.First(c => c.DisplayName(legacyNames) == cls).DisplayGost(legacyNames);
                result.Groups.Add(new SteelClassGroup { ClassName = cls, Gost = gost, Diameters = ds });
            }

            foreach (var mark in markList)
            {
                var row = new SteelSummaryRow { MarkName = mark.Name };
                foreach (var (cls, d, mass) in Items(mark))
                {
                    row.Masses.TryGetValue((cls, d), out var cur);
                    row.Masses[(cls, d)] = cur + mass;
                }
                foreach (var key in row.Masses.Keys.ToList())
                    row.Masses[key] = SpecCalculator.Round2(row.Masses[key]);
                foreach (var g in result.Groups)
                    row.ClassTotals[g.ClassName] = SpecCalculator.Round2(g.Diameters.Sum(d => row.Get(g.ClassName, d)));
                row.Total = SpecCalculator.Round2(row.ClassTotals.Values.Sum());
                result.Rows.Add(row);
            }
            return result;
        }
    }
}
