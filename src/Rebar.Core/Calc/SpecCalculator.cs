using System;
using System.Globalization;
using Rebar.Core.Catalog;
using Rebar.Core.Model;

namespace Rebar.Core.Calc
{
    /// <summary>Расчёт масс и длин позиций. Формулы перенесены из исходного макроса.</summary>
    public static class SpecCalculator
    {
        /// <summary>
        /// Арм.[S]: погонные метры по площади. Исходник (CommandButton57):
        /// F5 = 1000/(шаг·коэф); L = Fix(F5·S·слои / 5)·5 — округление вниз до 5 п.м.
        /// </summary>
        public static double AreaLinearMeters(double areaM2, double stepMm, double stepFactor, int layers)
        {
            if (stepMm <= 0 || stepFactor <= 0) return 0;
            var barsPerMeter = 1000.0 / (stepMm * stepFactor);
            var raw = barsPerMeter * areaM2 * Math.Max(1, layers);
            return Math.Floor(raw / 5.0) * 5.0;
        }

        /// <summary>Сетка: п.м. стержней каждого направления на площадь S.</summary>
        public static double MeshLinearMeters(double areaM2, double stepMm) =>
            stepMm <= 0 ? 0 : areaM2 * 1000.0 / stepMm;

        /// <summary>Пересчитывает UnitMass, TotalMass и вычисляемые длины позиции.</summary>
        public static void Recalculate(Position p)
        {
            var m = RebarCatalog.MassPerMeterKg(p.Diameter);
            switch (p.Kind)
            {
                case PositionKind.Pieces:
                case PositionKind.Detail:
                    p.UnitMass = Round3(m * p.LengthMm / 1000.0);
                    p.TotalMass = Round2(p.UnitMass * p.Count);
                    break;

                case PositionKind.Linear:
                    p.UnitMass = m;
                    p.TotalMass = Round2(m * p.LinearMeters);
                    break;

                case PositionKind.Area:
                    p.LinearMeters = AreaLinearMeters(p.AreaM2, p.StepMm, p.StepFactor, p.Layers);
                    p.UnitMass = m;
                    p.TotalMass = Round2(p.LinearMeters * m);
                    break;

                case PositionKind.Mesh:
                    var m2 = RebarCatalog.MassPerMeterKg(p.Diameter2);
                    var l1 = MeshLinearMeters(p.AreaM2, p.StepMm);
                    var l2 = MeshLinearMeters(p.AreaM2, p.Step2Mm);
                    p.LinearMeters = Round2(l1 + l2);
                    // масса 1 м² сетки
                    p.UnitMass = p.AreaM2 > 0 ? Round3((l1 * m + l2 * m2) / p.AreaM2) : 0;
                    p.TotalMass = Round2(l1 * m + l2 * m2);
                    break;
            }
        }

        public static double Round2(double v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
        public static double Round3(double v) => Math.Round(v, 3, MidpointRounding.AwayFromZero);

        public static string Fmt(double v, int digits = 2) =>
            v.ToString("0." + new string('#', digits), CultureInfo.InvariantCulture);

        public static string Fmt0(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>Тексты строки спецификации для позиции.</summary>
    public sealed class SpecRowText
    {
        public string Position { get; set; }
        public string Designation { get; set; }
        /// <summary>Наименование для таблицы: «Ø12 А500С, L=1500».</summary>
        public string Name { get; set; }
        /// <summary>Только диаметр и класс в формате AutoCAD: «%%c12А500С».</summary>
        public string DiameterText { get; set; }
        /// <summary>«L=1500мм», «Lобщ=12пм», «S=5м2».</summary>
        public string LengthText { get; set; }
        public string Count { get; set; }
        public string UnitMass { get; set; }
        public string TotalMass { get; set; }
        public string Note { get; set; }

        public static SpecRowText From(Position p, bool legacy, string diameterSign = "Ø")
        {
            var cls = RebarCatalog.FindClass(p.ClassName) ?? RebarCatalog.Default;
            var clsName = cls.DisplayName(legacy);
            var r = new SpecRowText
            {
                Position = p.Number.ToString(CultureInfo.InvariantCulture),
                Designation = cls.DisplayGost(legacy),
                DiameterText = "%%c" + p.Diameter + clsName,
                UnitMass = SpecCalculator.Fmt(p.UnitMass, 3),
                TotalMass = SpecCalculator.Fmt(p.TotalMass),
                Note = p.Note ?? "",
            };
            var d = diameterSign + p.Diameter + " " + clsName;

            switch (p.Kind)
            {
                case PositionKind.Pieces:
                case PositionKind.Detail:
                    r.LengthText = "L=" + SpecCalculator.Fmt0(p.LengthMm) + "мм";
                    r.Name = d + ", L=" + SpecCalculator.Fmt0(p.LengthMm);
                    r.Count = p.Count.ToString(CultureInfo.InvariantCulture);
                    break;
                case PositionKind.Linear:
                case PositionKind.Area:
                    r.LengthText = "Lобщ=" + SpecCalculator.Fmt0(p.LinearMeters) + "пм";
                    r.Name = d;
                    r.Count = "-";
                    if (string.IsNullOrEmpty(r.Note)) r.Note = "Lобщ=" + SpecCalculator.Fmt0(p.LinearMeters) + " п.м.";
                    break;
                case PositionKind.Mesh:
                    var cls2 = clsName;
                    r.DiameterText = p.Diameter + cls2 + "-" + SpecCalculator.Fmt0(p.StepMm) + " / " +
                                     p.Diameter2 + cls2 + "-" + SpecCalculator.Fmt0(p.Step2Mm);
                    r.LengthText = "S=" + SpecCalculator.Fmt0(p.AreaM2) + "м2";
                    r.Name = "Сетка " + d + "-" + SpecCalculator.Fmt0(p.StepMm) + " / " +
                             diameterSign + p.Diameter2 + " " + clsName + "-" + SpecCalculator.Fmt0(p.Step2Mm);
                    r.Count = "-";
                    if (string.IsNullOrEmpty(r.Note)) r.Note = "S=" + SpecCalculator.Fmt0(p.AreaM2) + " м²";
                    break;
            }
            return r;
        }
    }
}
