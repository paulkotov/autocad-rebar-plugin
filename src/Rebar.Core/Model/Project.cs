using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Serialization;

namespace Rebar.Core.Model
{
    /// <summary>Как считается позиция (соответствует вкладкам исходного макроса).</summary>
    public enum PositionKind
    {
        /// <summary>Арм.[мм]: длина стержня в мм × количество.</summary>
        Pieces,
        /// <summary>Арм.[п.м.]: общая длина в погонных метрах.</summary>
        Linear,
        /// <summary>Арм.[S]: раскладка по площади с шагом.</summary>
        Area,
        /// <summary>Сетка: два направления, площадь.</summary>
        Mesh,
        /// <summary>Гнутая деталь из вкладки «Детали».</summary>
        Detail,
    }

    /// <summary>Данные проекта, хранящиеся в DWG.</summary>
    public class RebarProject
    {
        public List<Mark> Marks { get; set; } = new List<Mark>();
        public ProjectSettings Settings { get; set; } = new ProjectSettings();
        public string CurrentMarkId { get; set; }

        public Mark FindMark(string id) => Marks.FirstOrDefault(m => m.Id == id);

        /// <summary>
        /// Марка выноски: имя, записанное в блоке, главнее Id (его могли исправить вручную);
        /// если такого имени нет — по Id.
        /// </summary>
        public Mark ResolveMark(string id, string name)
        {
            var byId = FindMark(id);
            if (string.IsNullOrWhiteSpace(name)) return byId;
            return Marks.FirstOrDefault(m => string.Equals(m.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) ?? byId;
        }

        public static RebarProject CreateDefault()
        {
            var p = new RebarProject();
            var m = new Mark { Name = "К-1", ConstructionType = "Колонна" };
            p.Marks.Add(m);
            p.CurrentMarkId = m.Id;
            return p;
        }
    }

    public class ProjectSettings
    {
        /// <summary>Писать старые обозначения (А-III, ГОСТ 5781-82*), как исходный макрос.</summary>
        public bool UseLegacyNames { get; set; }
        public string TextLayer { get; set; } = "007_ТЕКСТ";
        public string TableLayer { get; set; } = "008_ТАБЛИЦА";
        /// <summary>Высота текста на листе, мм (умножается на масштаб).</summary>
        public double TextHeight { get; set; } = 3.0;
        public double TableTextHeight { get; set; } = 2.5;
    }

    /// <summary>Марка (конструкция). Номера позиций уникальны внутри марки.</summary>
    public class Mark
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "";
        public string ConstructionType { get; set; } = "Колонна";
        /// <summary>Класс бетона, например «В25».</summary>
        public string ConcreteClass { get; set; } = "В25";
        public List<Position> Positions { get; set; } = new List<Position>();

        public Position FindPosition(int number) => Positions.FirstOrDefault(p => p.Number == number);

        public int NextFreeNumber()
        {
            var n = 1;
            var used = new HashSet<int>(Positions.Select(p => p.Number));
            while (used.Contains(n)) n++;
            return n;
        }

        public override string ToString() => Name;
    }

    public class ShapeParamValue
    {
        public ShapeParamValue() { }
        public ShapeParamValue(string key, double value) { Key = key; Value = value; }

        [XmlAttribute] public string Key { get; set; }
        [XmlAttribute] public double Value { get; set; }
    }

    /// <summary>Позиция арматуры в марке.</summary>
    public class Position
    {
        public int Number { get; set; }
        public PositionKind Kind { get; set; } = PositionKind.Pieces;
        public string ClassName { get; set; } = "А500С";
        public int Diameter { get; set; } = 12;

        /// <summary>Длина стержня, мм (Pieces, Detail).</summary>
        public double LengthMm { get; set; }
        /// <summary>Количество, шт. (Pieces, Detail).</summary>
        public int Count { get; set; } = 1;

        /// <summary>Общая длина, п.м. (Linear — вводится; Area/Mesh — вычисляется).</summary>
        public double LinearMeters { get; set; }

        /// <summary>Площадь, м² (Area, Mesh).</summary>
        public double AreaM2 { get; set; }
        /// <summary>Шаг, мм (Area; для Mesh — первое направление).</summary>
        public double StepMm { get; set; } = 200;
        /// <summary>Коэффициент шага 1 / 0.5 / 0.25 (Area), как в исходнике.</summary>
        public double StepFactor { get; set; } = 1;
        /// <summary>Число слоёв / направлений (Area).</summary>
        public int Layers { get; set; } = 1;

        /// <summary>Сетка: второе направление.</summary>
        public int Diameter2 { get; set; } = 12;
        public double Step2Mm { get; set; } = 200;

        /// <summary>Деталь: идентификатор формы и параметры.</summary>
        public string ShapeId { get; set; }
        public List<ShapeParamValue> ShapeParams { get; set; } = new List<ShapeParamValue>();

        public string Note { get; set; } = "";

        /// <summary>Рассчитанные массы, кг (хранятся, чтобы таблицы строились без пересчёта).</summary>
        public double UnitMass { get; set; }
        public double TotalMass { get; set; }

        public Position Clone()
        {
            var c = (Position)MemberwiseClone();
            c.ShapeParams = ShapeParams.Select(p => new ShapeParamValue(p.Key, p.Value)).ToList();
            return c;
        }
    }
}
