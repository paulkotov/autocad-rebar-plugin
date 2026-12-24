using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Rebar.Core.Calc;
using Rebar.Core.Model;
using Rebar.UI.Services;

namespace Rebar.Cad
{
    /// <summary>
    /// Блоки плагина (имена начинаются с «RE_»): выноска позиции и строка спецификации.
    /// Определения строятся в мм листа, вхождение вставляется с масштабом чертежа.
    /// Здесь нет обращений к редактору, поэтому код проверяется в консольном AutoCAD (tools/Rebar.CadCheck).
    /// </summary>
    internal static class RebarBlocks
    {
        internal const string RegApp = "REBAR";
        internal const string Prefix = "RE_";
        internal const string LeaderPrefix = Prefix + "Выноска_";
        internal const string RowName = Prefix + "Строка_спецификации";

        // Атрибуты выноски
        internal const string TagNumber = "ПОЗИЦИЯ";
        internal const string TagSub = "ОПИСАНИЕ";
        internal const string TagMark = "КОНСТРУКЦИЯ";

        // Атрибуты строки спецификации
        internal const string TagRowPosition = "ПОЗ";
        internal const string TagRowGost = "ОБОЗНАЧЕНИЕ";
        internal const string TagRowDiameter = "ДИАМЕТР";
        internal const string TagRowLength = "ДЛИНА";
        internal const string TagRowCount = "КОЛ";
        internal const string TagRowUnit = "МАССА_ЕД";
        internal const string TagRowTotal = "МАССА_ВСЕГО";
        internal const string TagRowNote = "ПРИМЕЧАНИЕ";

        // ---------- Выноска ----------

        /// <summary>
        /// Выноска: стрелка в точке элемента (базовая точка блока), полка в точке номера.
        /// Геометрия у каждой выноски своя, поэтому и определение своё: RE_Выноска_1, RE_Выноска_2…
        /// </summary>
        public static ObjectId InsertLeader(Transaction tr, Database db, Point3d tip, Point3d label, Mark mark, Position position,
            string subText, ProjectSettings settings, double scale)
        {
            var h = settings.TextHeight;
            var number = position.Number.ToString();
            subText = string.IsNullOrWhiteSpace(subText) ? "" : subText.Trim();

            var width = Math.Max(TextWidth(db, number, h), TextWidth(db, subText, h)) + 0.6 * h;
            var end = new Point2d((label.X - tip.X) / scale, (label.Y - tip.Y) / scale);
            var right = end.X >= 0;
            var shelfEnd = new Point2d(end.X + (right ? width : -width), end.Y);
            var middle = (end.X + shelfEnd.X) / 2;

            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            var n = 1;
            while (bt.Has(LeaderPrefix + n)) n++;
            var def = NewDefinition(tr, db, LeaderPrefix + n);

            var pl = new Polyline();
            Neutral(pl, db);
            pl.AddVertexAt(0, Point2d.Origin, 0, 0, 0);
            var shaft = end - Point2d.Origin;
            var arrow = 0.8 * h;
            if (shaft.Length > arrow)
            {
                // стрелка — сегмент переменной ширины
                pl.SetEndWidthAt(0, arrow / 3);
                pl.AddVertexAt(1, Point2d.Origin + shaft.GetNormal() * arrow, 0, 0, 0);
            }
            if (shaft.Length > 1e-6) pl.AddVertexAt(pl.NumberOfVertices, end, 0, 0, 0);
            pl.AddVertexAt(pl.NumberOfVertices, shelfEnd, 0, 0, 0);
            Append(tr, def, pl);

            AddAttribute(tr, db, def, TagNumber, "Номер позиции", new Point3d(middle, end.Y + 0.3 * h, 0), h,
                TextHorizontalMode.TextCenter, TextVerticalMode.TextBase);
            AddAttribute(tr, db, def, TagSub, "Диаметр, класс, шаг", new Point3d(middle, end.Y - 0.3 * h, 0), h,
                TextHorizontalMode.TextCenter, TextVerticalMode.TextTop);
            AddAttribute(tr, db, def, TagMark, "Конструкция (марка)", new Point3d(middle, end.Y + 1.8 * h, 0), h,
                TextHorizontalMode.TextCenter, TextVerticalMode.TextBase, invisible: true);

            EnsureRegApp(tr, db);
            var br = Insert(tr, db, def, tip, scale, settings.TextLayer, new Dictionary<string, string>
            {
                [TagNumber] = number,
                [TagSub] = subText,
                [TagMark] = mark.Name ?? "",
            });
            br.XData = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegApp),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, mark.Id),
                new TypedValue((int)DxfCode.ExtendedDataInteger32, position.Number));
            return br.ObjectId;
        }

        /// <summary>
        /// Позиция из выноски. Видимые атрибуты блока главнее скрытых XData (их могли поправить вручную);
        /// старые мультивыноски без атрибутов читаются по XData.
        /// </summary>
        public static PositionRef ReadLeader(Transaction tr, Entity ent)
        {
            string markId = null, markName = null;
            int? number = null;

            using (var xd = ent.GetXDataForApplication(RegApp))
            {
                if (xd != null)
                    foreach (var tv in xd.AsArray())
                    {
                        if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString) markId = tv.Value as string;
                        else if (tv.TypeCode == (int)DxfCode.ExtendedDataInteger32) number = Convert.ToInt32(tv.Value);
                    }
            }
            if (ent is BlockReference br && NameOf(tr, br).StartsWith(LeaderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var a = Attributes(tr, br);
                if (a.TryGetValue(TagMark, out var m)) markName = m.TextString.Trim();
                if (a.TryGetValue(TagNumber, out var t) && int.TryParse(t.TextString.Trim(), out var v)) number = v;
            }
            if (number == null || (markId == null && string.IsNullOrEmpty(markName))) return null;
            return new PositionRef { MarkId = markId, MarkName = markName, Number = number.Value };
        }

        /// <summary>Записать новое имя марки во все её выноски. Возвращает число обновлённых блоков.</summary>
        public static int UpdateMarkName(Transaction tr, Database db, Mark mark)
        {
            var count = 0;
            foreach (ObjectId id in (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead))
            {
                var def = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (!def.Name.StartsWith(LeaderPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (ObjectId refId in def.GetBlockReferenceIds(true, false))
                {
                    var br = (BlockReference)tr.GetObject(refId, OpenMode.ForRead);
                    using (var xd = br.GetXDataForApplication(RegApp))
                    {
                        if (xd == null || !xd.AsArray().Any(t => t.TypeCode == (int)DxfCode.ExtendedDataAsciiString && (string)t.Value == mark.Id)) continue;
                    }
                    if (!Attributes(tr, br).TryGetValue(TagMark, out var att) || att.TextString == mark.Name) continue;
                    // выноска может лежать на заблокированном слое
                    ((AttributeReference)tr.GetObject(att.ObjectId, OpenMode.ForWrite, false, true)).TextString = mark.Name;
                    count++;
                }
            }
            return count;
        }

        // ---------- Строка спецификации ----------

        /// <summary>
        /// Строка спецификации. Базовая точка — левый нижний угол ячейки «Кол.», смещения как в исходнике.
        /// Определение одно на чертёж; если его изменили в редакторе блоков, используется изменённое.
        /// </summary>
        public static ObjectId InsertRow(Transaction tr, Database db, Point3d at, SpecRowText row, SpecRowFlags flags,
            ProjectSettings settings, double scale)
        {
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            var def = bt.Has(RowName)
                ? (BlockTableRecord)tr.GetObject(bt[RowName], OpenMode.ForRead)
                : CreateRowDefinition(tr, db, settings.TextHeight);

            string On(bool on, string s) => on ? s ?? "" : "";
            var br = Insert(tr, db, def, at, scale, settings.TextLayer, new Dictionary<string, string>
            {
                [TagRowPosition] = On(flags.Position, row.Position),
                [TagRowGost] = On(flags.Gost, row.Designation),
                [TagRowDiameter] = On(flags.Diameter, row.DiameterText),
                [TagRowLength] = On(flags.Length, row.LengthText),
                [TagRowCount] = On(flags.Count, row.Count),
                [TagRowUnit] = row.UnitMass ?? "",
                [TagRowTotal] = row.TotalMass ?? "",
                [TagRowNote] = On(row.Note != row.LengthText, row.Note),
            });
            return br.ObjectId;
        }

        private static BlockTableRecord CreateRowDefinition(Transaction tr, Database db, double h)
        {
            var def = NewDefinition(tr, db, RowName);
            void A(string tag, string prompt, double dx) =>
                AddAttribute(tr, db, def, tag, prompt, new Point3d(dx, 2, 0), h, TextHorizontalMode.TextLeft, TextVerticalMode.TextBase);

            A(TagRowPosition, "Позиция", -135);
            A(TagRowGost, "Обозначение (ГОСТ)", -115);
            A(TagRowDiameter, "Диаметр и класс", -55);
            A(TagRowLength, "Длина", -25);
            A(TagRowCount, "Количество", 2);
            A(TagRowUnit, "Масса ед., кг", 12);
            A(TagRowTotal, "Масса всего, кг", 29);
            A(TagRowNote, "Примечание", 47);
            return def;
        }

        // ---------- Общее ----------

        /// <summary>Имя блока (для динамических — имя исходного определения).</summary>
        public static string NameOf(Transaction tr, BlockReference br) =>
            ((BlockTableRecord)tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead)).Name;

        public static Dictionary<string, AttributeReference> Attributes(Transaction tr, BlockReference br)
        {
            var d = new Dictionary<string, AttributeReference>(StringComparer.OrdinalIgnoreCase);
            foreach (ObjectId id in br.AttributeCollection)
                if (tr.GetObject(id, OpenMode.ForRead) is AttributeReference a && !d.ContainsKey(a.Tag))
                    d.Add(a.Tag, a);
            return d;
        }

        /// <summary>Видимый непустой атрибут, ближайший к точке щелчка (WCS).</summary>
        public static AttributeReference NearestAttribute(Transaction tr, BlockReference br, Point3d p)
        {
            AttributeReference best = null;
            var bestDistance = double.MaxValue;
            foreach (var a in Attributes(tr, br).Values)
            {
                if (a.Invisible || string.IsNullOrWhiteSpace(a.TextString)) continue;
                var e = a.GeometricExtents;
                var dx = Math.Max(0, Math.Max(e.MinPoint.X - p.X, p.X - e.MaxPoint.X));
                var dy = Math.Max(0, Math.Max(e.MinPoint.Y - p.Y, p.Y - e.MaxPoint.Y));
                var distance = dx * dx + dy * dy;
                if (distance >= bestDistance) continue;
                best = a;
                bestDistance = distance;
            }
            return best;
        }

        private static BlockTableRecord NewDefinition(Transaction tr, Database db, string name)
        {
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
            var def = new BlockTableRecord { Name = name, Origin = Point3d.Origin };
            bt.Add(def);
            tr.AddNewlyCreatedDBObject(def, true);
            return def;
        }

        private static BlockReference Insert(Transaction tr, Database db, BlockTableRecord def, Point3d at, double scale, string layer,
            IDictionary<string, string> values)
        {
            var br = new BlockReference(at, def.ObjectId);
            br.SetDatabaseDefaults(db);
            br.ScaleFactors = new Scale3d(scale);
            if (!string.IsNullOrWhiteSpace(layer)) br.Layer = layer;
            Append(tr, (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite), br);

            foreach (ObjectId id in def)
            {
                if (!(tr.GetObject(id, OpenMode.ForRead) is AttributeDefinition ad) || ad.Constant) continue;
                var ar = new AttributeReference();
                ar.SetAttributeFromBlock(ad, br.BlockTransform);
                if (values.TryGetValue(ad.Tag, out var s)) ar.TextString = s;
                br.AttributeCollection.AppendAttribute(ar);
                tr.AddNewlyCreatedDBObject(ar, true);
                ar.AdjustAlignment(db);
            }
            return br;
        }

        private static void AddAttribute(Transaction tr, Database db, BlockTableRecord def, string tag, string prompt, Point3d at, double h,
            TextHorizontalMode hm, TextVerticalMode vm, bool invisible = false)
        {
            var ad = new AttributeDefinition();
            Neutral(ad, db);
            ad.Tag = tag;
            ad.Prompt = prompt;
            ad.TextString = "";
            ad.TextStyleId = db.Textstyle;
            ad.Height = h;
            ad.Invisible = invisible;
            ad.HorizontalMode = hm;
            ad.VerticalMode = vm;
            if (hm == TextHorizontalMode.TextLeft && vm == TextVerticalMode.TextBase) ad.Position = at;
            else ad.AlignmentPoint = at;
            Append(tr, def, ad);
            ad.AdjustAlignment(db);
        }

        /// <summary>Слой 0 и «По слою»: содержимое блока принимает слой вхождения, а не текущие свойства чертежа.</summary>
        private static void Neutral(Entity e, Database db)
        {
            e.SetDatabaseDefaults(db);
            e.LayerId = db.LayerZero;
            e.ColorIndex = 256;
            e.LinetypeId = db.ByLayerLinetype;
            e.LineWeight = LineWeight.ByLayer;
        }

        private static void Append(Transaction tr, BlockTableRecord owner, Entity e)
        {
            owner.AppendEntity(e);
            tr.AddNewlyCreatedDBObject(e, true);
        }

        private static double TextWidth(Database db, string s, double h)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            using (var t = new DBText())
            {
                t.SetDatabaseDefaults(db);
                t.TextStyleId = db.Textstyle;
                t.Height = h;
                t.TextString = s;
                var e = t.GeometricExtents;
                return e.MaxPoint.X - e.MinPoint.X;
            }
        }

        private static void EnsureRegApp(Transaction tr, Database db)
        {
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (rat.Has(RegApp)) return;
            rat.UpgradeOpen();
            var rec = new RegAppTableRecord { Name = RegApp };
            rat.Add(rec);
            tr.AddNewlyCreatedDBObject(rec, true);
        }
    }
}
