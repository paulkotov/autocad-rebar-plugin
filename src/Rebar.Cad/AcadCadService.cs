using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Rebar.Core.Calc;
using Rebar.Core.Model;
using Rebar.Core.Shapes;
using Rebar.UI.Services;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace Rebar.Cad
{
    /// <summary>Реализация ICadService для AutoCAD. Каждое действие — одна транзакция (отменяется командой U).</summary>
    internal sealed class AcadCadService : ICadService
    {
        private static Document Doc => AcApp.DocumentManager.MdiActiveDocument
                                       ?? throw new InvalidOperationException("Нет открытого чертежа.");

        // ---------- Масштаб ----------

        /// <summary>Как GetScale исходника: DIMSCALE в модели, 1 в листе, 1/CustomScale в активном видовом экране.</summary>
        public double GetDrawingScale()
        {
            var doc = Doc;
            double scale;
            if (Convert.ToInt32(AcApp.GetSystemVariable("TILEMODE")) == 1)
            {
                scale = Convert.ToDouble(AcApp.GetSystemVariable("DIMSCALE"));
            }
            else if (Convert.ToInt32(AcApp.GetSystemVariable("CVPORT")) == 1)
            {
                scale = 1;
            }
            else
            {
                using (doc.LockDocument())
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    var vp = tr.GetObject(doc.Editor.CurrentViewportObjectId, OpenMode.ForRead) as Viewport;
                    scale = vp != null && vp.CustomScale > 0 ? 1 / vp.CustomScale : 1;
                    tr.Commit();
                }
            }
            if (scale <= 0) scale = 1;
            return Math.Round(scale, 4);
        }

        // ---------- Ввод с чертежа ----------

        public double? PickNumber(string prompt)
        {
            var doc = Doc;
            FocusDrawing();
            using (doc.LockDocument())
            {
                var opt = new PromptEntityOptions("\n" + prompt + ": ");
                opt.SetRejectMessage("\nНужен текст, мтекст, размер или мультивыноска или блок с атрибутами.");
                opt.AddAllowedClass(typeof(DBText), false);
                opt.AddAllowedClass(typeof(MText), false);
                opt.AddAllowedClass(typeof(Dimension), false);
                opt.AddAllowedClass(typeof(MLeader), false);
                opt.AddAllowedClass(typeof(BlockReference), false);
                var res = doc.Editor.GetEntity(opt);
                if (res.Status != PromptStatus.OK) return null;

                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    var ent = tr.GetObject(res.ObjectId, OpenMode.ForRead);
                    // в блоке (строка спецификации, выноска) берём атрибут, по которому щёлкнули
                    if (ent is BlockReference br)
                        ent = RebarBlocks.NearestAttribute(tr, br, res.PickedPoint.TransformBy(doc.Editor.CurrentUserCoordinateSystem));
                    var value = NumberOf(ent);
                    tr.Commit();
                    if (value == null) doc.Editor.WriteMessage("\nВ выбранном объекте нет числа.");
                    return value;
                }
            }
        }

        public double? PickDistance()
        {
            var doc = Doc;
            FocusDrawing();
            using (doc.LockDocument())
            {
                var p1 = doc.Editor.GetPoint("\nУкажите начальную точку: ");
                if (p1.Status != PromptStatus.OK) return null;
                var opt = new PromptPointOptions("\nУкажите конечную точку: ") { UseBasePoint = true, BasePoint = p1.Value };
                var p2 = doc.Editor.GetPoint(opt);
                if (p2.Status != PromptStatus.OK) return null;
                return Math.Round(p1.Value.DistanceTo(p2.Value), 1);
            }
        }

        public double? PickCurvesLength()
        {
            var ids = Select("\nВыберите линии, полилинии, дуги: ", "LINE,ARC,LWPOLYLINE,POLYLINE,SPLINE,ELLIPSE,CIRCLE");
            if (ids == null) return null;
            var doc = Doc;
            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                double sum = 0;
                foreach (var id in ids)
                    if (tr.GetObject(id, OpenMode.ForRead) is Curve c)
                        sum += c.GetDistanceAtParameter(c.EndParam) - c.GetDistanceAtParameter(c.StartParam);
                tr.Commit();
                doc.Editor.WriteMessage($"\nОбъектов: {ids.Length}, сумма длин: {sum:0.#}");
                return Math.Round(sum, 1);
            }
        }

        public int? CountObjects()
        {
            var ids = Select("\nВыберите объекты для подсчёта: ", (string)null);
            if (ids == null) return null;
            Doc.Editor.WriteMessage($"\nВыбрано объектов: {ids.Length}");
            return ids.Length;
        }

        public double? PickAreaM2()
        {
            var ids = Select("\nВыберите замкнутые контуры или штриховки: ", "LWPOLYLINE,POLYLINE,CIRCLE,ELLIPSE,SPLINE,HATCH,REGION");
            if (ids == null) return null;
            var doc = Doc;
            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                double sum = 0;
                var skipped = 0;
                foreach (var id in ids)
                {
                    var o = tr.GetObject(id, OpenMode.ForRead);
                    switch (o)
                    {
                        case Hatch h: sum += h.Area; break;
                        case Region r: sum += r.Area; break;
                        case Curve c when c.Closed: sum += c.Area; break;
                        default: skipped++; break;
                    }
                }
                tr.Commit();
                if (skipped > 0) doc.Editor.WriteMessage($"\nПропущено незамкнутых контуров: {skipped}");
                // единицы чертежа — мм
                return Math.Round(sum / 1e6, 3);
            }
        }

        public IList<PickedText> SelectTexts()
        {
            var ids = Select("\nВыберите тексты: ", new SelectionFilter(new[]
            {
                new TypedValue((int)DxfCode.Operator, "<OR"),
                new TypedValue((int)DxfCode.Start, "TEXT,MTEXT,DIMENSION,MULTILEADER"),
                new TypedValue((int)DxfCode.Operator, "<AND"),
                new TypedValue((int)DxfCode.Start, "INSERT"),
                new TypedValue((int)DxfCode.BlockName, RebarBlocks.Prefix + "*"),
                new TypedValue((int)DxfCode.Operator, "AND>"),
                new TypedValue((int)DxfCode.Operator, "OR>"),
            }));
            if (ids == null) return null;
            var doc = Doc;
            var list = new List<PickedText>();
            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                string rowTag = null; // графа строк спецификации — спрашиваем один раз на выбор
                foreach (var id in ids)
                {
                    var o = tr.GetObject(id, OpenMode.ForRead);
                    if (o is BlockReference br)
                    {
                        var tag = RebarBlocks.TagNumber;
                        if (string.Equals(RebarBlocks.NameOf(tr, br), RebarBlocks.RowName, StringComparison.OrdinalIgnoreCase))
                        {
                            if (rowTag == null) rowTag = AskRowColumn(doc.Editor);
                            if (rowTag == null) return null;
                            tag = rowTag;
                        }
                        if (!RebarBlocks.Attributes(tr, br).TryGetValue(tag, out var att)) continue;
                        o = att;
                    }
                    list.Add(new PickedText { Text = TextOf(o), Value = NumberOf(o), Handle = o.Handle.ToString() });
                }
                tr.Commit();
            }
            // порядок — сверху вниз удобнее для проверки, но AutoCAD отдаёт как выбрано; оставляем как есть
            return list;
        }

        // ---------- Выноски позиций ----------

        public PositionRef PickPositionLeader()
        {
            var doc = Doc;
            FocusDrawing();
            using (doc.LockDocument())
            {
                var opt = new PromptEntityOptions("\nВыберите выноску позиции: ");
                var res = doc.Editor.GetEntity(opt);
                if (res.Status != PromptStatus.OK) return null;
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    var ent = (Entity)tr.GetObject(res.ObjectId, OpenMode.ForRead);
                    var r = RebarBlocks.ReadLeader(tr, ent);
                    tr.Commit();
                    if (r == null) doc.Editor.WriteMessage("\nЭто не выноска позиции (нет данных плагина).");
                    return r;
                }
            }
        }

        public bool PlaceLeader(Mark mark, Position position, LeaderOptions options, ProjectSettings settings, double scale)
        {
            var doc = Doc;
            FocusDrawing();
            using (doc.LockDocument())
            {
                var ed = doc.Editor;
                var p1 = ed.GetPoint("\nУкажите элемент (начало выноски): ");
                if (p1.Status != PromptStatus.OK) return false;
                var p2 = ed.GetPoint(new PromptPointOptions("\nУкажите место номера позиции: ") { UseBasePoint = true, BasePoint = p1.Value });
                if (p2.Status != PromptStatus.OK) return false;

                var ucs = ed.CurrentUserCoordinateSystem;
                var a = p1.Value.TransformBy(ucs);
                var b = p2.Value.TransformBy(ucs);
                var db = doc.Database;
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(tr, db, settings.TextLayer);
                    RebarBlocks.InsertLeader(tr, db, a, b, mark, position, options?.SubText, settings, scale);
                    tr.Commit();
                }
                return true;
            }
        }

        public int UpdateMarkName(Mark mark)
        {
            var doc = Doc;
            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var count = RebarBlocks.UpdateMarkName(tr, doc.Database, mark);
                tr.Commit();
                return count;
            }
        }

        // ---------- Строка спецификации ----------

        /// <summary>
        /// Строка (блок RE_Строка_спецификации) по точке, как в исходнике (CommandButton49): точка — левый нижний угол ячейки «Кол.»
        /// таблицы шириной 205 (поз. 20 | обозначение 60 | наименование 60 | кол. 10 | ед. 15 | всего 20 | прим. 20).
        /// </summary>
        public bool InsertSpecRow(SpecRowText row, SpecRowFlags flags, ProjectSettings settings, double scale)
        {
            var doc = Doc;
            FocusDrawing();
            using (doc.LockDocument())
            {
                var res = doc.Editor.GetPoint("\nТочка строки (левый нижний угол ячейки «Кол.»): ");
                if (res.Status != PromptStatus.OK) return false;
                var p = res.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
                var db = doc.Database;

                using (var tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(tr, db, settings.TextLayer);
                    RebarBlocks.InsertRow(tr, db, p, row, flags, settings, scale);
                    tr.Commit();
                }
                return true;
            }
        }

        // ---------- Таблицы ----------

        public bool DrawSpecTable(Mark mark, ProjectSettings settings, double scale)
        {
            var doc = Doc;
            FocusDrawing();
            using (doc.LockDocument())
            {
                var res = doc.Editor.GetPoint("\nЛевый верхний угол спецификации: ");
                if (res.Status != PromptStatus.OK) return false;
                var p = res.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
                var db = doc.Database;
                var widths = new[] { 20.0, 60, 60, 10, 15, 20, 20 };
                var positions = mark.Positions.OrderBy(x => x.Number).ToList();
                // титул, шапка, «Сборочные единицы, детали», позиции, «Материалы», бетон
                var rows = 2 + 1 + positions.Count + 2;

                using (var tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(tr, db, settings.TableLayer);
                    var t = NewTable(db, p, rows, widths, scale, settings);

                    Title(t, $"Спецификация арматуры — {mark.Name}", widths.Length);
                    var head = new[] { "Поз.", "Обозначение", "Наименование", "Кол.", "Масса\\Pед., кг", "Масса\\Pвсего, кг", "Приме-\\Pчание" };
                    for (var c = 0; c < head.Length; c++) Cell(t, 1, c, head[c], CellAlignment.MiddleCenter);
                    t.Rows[1].Height = 15 * scale;

                    var r = 2;
                    Section(t, r++, "Сборочные единицы, детали", widths.Length);
                    foreach (var pos in positions)
                    {
                        var s = SpecRowText.From(pos, settings.UseLegacyNames);
                        Cell(t, r, 0, s.Position, CellAlignment.MiddleCenter);
                        Cell(t, r, 1, s.Designation, CellAlignment.MiddleLeft);
                        Cell(t, r, 2, s.Name, CellAlignment.MiddleLeft);
                        Cell(t, r, 3, s.Count, CellAlignment.MiddleCenter);
                        Cell(t, r, 4, s.UnitMass, CellAlignment.MiddleCenter);
                        Cell(t, r, 5, s.TotalMass, CellAlignment.MiddleCenter);
                        Cell(t, r, 6, s.Note, CellAlignment.MiddleLeft);
                        r++;
                    }
                    Section(t, r++, "Материалы", widths.Length);
                    Cell(t, r, 2, "Бетон класса " + mark.ConcreteClass, CellAlignment.MiddleLeft);
                    Cell(t, r, 6, "м³", CellAlignment.MiddleLeft);

                    t.Layer = settings.TableLayer;
                    t.GenerateLayout();
                    AddToCurrentSpace(tr, db, t);
                    tr.Commit();
                }
                return true;
            }
        }

        public bool DrawSteelSummary(IList<Mark> marks, ProjectSettings settings, double scale)
        {
            var summary = SteelSummary.Build(marks, settings.UseLegacyNames);
            if (summary.Groups.Count == 0) return false;

            var doc = Doc;
            FocusDrawing();
            using (doc.LockDocument())
            {
                var res = doc.Editor.GetPoint("\nЛевый верхний угол ведомости: ");
                if (res.Status != PromptStatus.OK) return false;
                var p = res.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
                var db = doc.Database;

                var widths = new List<double> { 30 };
                foreach (var g in summary.Groups)
                {
                    widths.AddRange(g.Diameters.Select(_ => 12.0));
                    widths.Add(15);
                }
                widths.Add(15);
                var cols = widths.Count;
                var rows = 5 + summary.Rows.Count;

                using (var tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(tr, db, settings.TableLayer);
                    var t = NewTable(db, p, rows, widths.ToArray(), scale, settings);

                    Title(t, "Ведомость расхода стали, кг", cols);
                    Cell(t, 1, 0, "Марка\\Pэлемента", CellAlignment.MiddleCenter);
                    Merge(t, 1, 0, 4, 0);
                    Cell(t, 1, 1, "Изделия арматурные", CellAlignment.MiddleCenter);
                    Merge(t, 1, 1, 1, cols - 2);
                    Cell(t, 1, cols - 1, "Всего", CellAlignment.MiddleCenter);
                    Merge(t, 1, cols - 1, 4, cols - 1);

                    var c = 1;
                    foreach (var g in summary.Groups)
                    {
                        var span = g.Diameters.Count + 1;
                        Cell(t, 2, c, "Арматура класса " + g.ClassName, CellAlignment.MiddleCenter);
                        Merge(t, 2, c, 2, c + span - 1);
                        Cell(t, 3, c, g.Gost, CellAlignment.MiddleCenter);
                        Merge(t, 3, c, 3, c + span - 1);
                        for (var i = 0; i < g.Diameters.Count; i++)
                            Cell(t, 4, c + i, "\\U+2205" + g.Diameters[i], CellAlignment.MiddleCenter);
                        Cell(t, 4, c + g.Diameters.Count, "Итого", CellAlignment.MiddleCenter);

                        for (var r = 0; r < summary.Rows.Count; r++)
                        {
                            var row = summary.Rows[r];
                            for (var i = 0; i < g.Diameters.Count; i++)
                            {
                                var v = row.Get(g.ClassName, g.Diameters[i]);
                                Cell(t, 5 + r, c + i, v > 0 ? SpecCalculator.Fmt(v) : "-", CellAlignment.MiddleCenter);
                            }
                            row.ClassTotals.TryGetValue(g.ClassName, out var tot);
                            Cell(t, 5 + r, c + g.Diameters.Count, tot > 0 ? SpecCalculator.Fmt(tot) : "-", CellAlignment.MiddleCenter);
                        }
                        c += span;
                    }
                    for (var r = 0; r < summary.Rows.Count; r++)
                    {
                        Cell(t, 5 + r, 0, summary.Rows[r].MarkName, CellAlignment.MiddleCenter);
                        Cell(t, 5 + r, cols - 1, SpecCalculator.Fmt(summary.Rows[r].Total), CellAlignment.MiddleCenter);
                    }

                    t.Layer = settings.TableLayer;
                    t.GenerateLayout();
                    AddToCurrentSpace(tr, db, t);
                    tr.Commit();
                }
                return true;
            }
        }

        // ---------- Эскиз детали ----------

        public bool DrawDetailSketch(ShapeResult shape, Position position, ProjectSettings settings, double scale)
        {
            if (shape == null || shape.Sketch.Count < 2) return false;
            var doc = Doc;
            FocusDrawing();
            using (doc.LockDocument())
            {
                var res = doc.Editor.GetPoint("\nТочка эскиза (левый нижний угол): ");
                if (res.Status != PromptStatus.OK) return false;
                var origin = res.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
                var db = doc.Database;
                var h = settings.TableTextHeight * scale;

                // вписываем эскиз в рамку 45×22 мм листа
                var minX = shape.Sketch.Min(q => q.X);
                var maxX = shape.Sketch.Max(q => q.X);
                var minY = shape.Sketch.Min(q => q.Y);
                var maxY = shape.Sketch.Max(q => q.Y);
                var w = Math.Max(maxX - minX, 1e-6);
                var hh = Math.Max(maxY - minY, 1e-6);
                var k = Math.Min(45 * scale / w, 22 * scale / hh);
                Point2d Map(SketchPoint q) => new Point2d(origin.X + (q.X - minX) * k, origin.Y + 2 * h + (q.Y - minY) * k);

                using (var tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(tr, db, settings.TextLayer);
                    var pl = new Polyline();
                    pl.SetDatabaseDefaults(db);
                    for (var i = 0; i < shape.Sketch.Count; i++) pl.AddVertexAt(i, Map(shape.Sketch[i]), 0, 0, 0);
                    pl.Closed = shape.Closed;
                    pl.Layer = settings.TextLayer;
                    pl.ConstantWidth = 0.4 * scale;
                    AddToCurrentSpace(tr, db, pl);

                    // подписи участков у середин отрезков
                    var cx = shape.Sketch.Average(q => q.X);
                    var cy = shape.Sketch.Average(q => q.Y);
                    var center = Map(new SketchPoint(cx, cy));
                    for (var i = 0; i < shape.SegmentLabels.Count && i + 1 < shape.Sketch.Count; i++)
                    {
                        var label = shape.SegmentLabels[i];
                        if (string.IsNullOrEmpty(label)) continue;
                        var a = Map(shape.Sketch[i]);
                        var b = Map(shape.Sketch[i + 1]);
                        var mid = new Point2d((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                        var dir = b - a;
                        if (dir.Length < 1e-9) continue;
                        var angle = Math.Atan2(dir.Y, dir.X);
                        if (angle > Math.PI / 2 + 1e-6) angle -= Math.PI;
                        if (angle < -Math.PI / 2 + 1e-6) angle += Math.PI;
                        var normal = new Vector2d(-dir.Y, dir.X).GetNormal();
                        if (normal.DotProduct(mid - center) < 0) normal = normal.Negate();
                        var at = mid + normal * (0.8 * h);
                        AddText(tr, db, label, new Point3d(at.X, at.Y, origin.Z), h, angle, settings.TextLayer, TextHorizontalMode.TextCenter, TextVerticalMode.TextVerticalMid);
                    }

                    // подписи: номер позиции и длина
                    AddText(tr, db, $"поз. {position.Number}   \\U+2205{position.Diameter}  L={SpecCalculator.Fmt0(shape.LengthMm)}",
                        new Point3d(origin.X, origin.Y, origin.Z), h, 0, settings.TextLayer, TextHorizontalMode.TextLeft, TextVerticalMode.TextBase);
                    tr.Commit();
                }
                return true;
            }
        }

        public void SaveProject(RebarProject project) => DwgStore.Save(AcApp.DocumentManager.MdiActiveDocument, project);

        // ---------- Вспомогательное ----------

        private static void FocusDrawing()
        {
            try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch { /* не критично */ }
        }

        /// <summary>Какую графу строк спецификации суммировать; null — отмена.</summary>
        private static string AskRowColumn(Editor ed)
        {
            var opt = new PromptKeywordOptions("\nВыбраны строки спецификации. Что взять из них") { AllowNone = true };
            opt.Keywords.Add("Всего");
            opt.Keywords.Add("Единица");
            opt.Keywords.Add("Количество");
            opt.Keywords.Add("Длина");
            opt.Keywords.Default = "Всего";
            var res = ed.GetKeywords(opt);
            if (res.Status != PromptStatus.OK && res.Status != PromptStatus.None) return null;
            switch (res.StringResult)
            {
                case "Единица": return RebarBlocks.TagRowUnit;
                case "Количество": return RebarBlocks.TagRowCount;
                case "Длина": return RebarBlocks.TagRowLength;
                default: return RebarBlocks.TagRowTotal;
            }
        }

        private static ObjectId[] Select(string prompt, string dxfFilter) =>
            Select(prompt, dxfFilter == null ? null : new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, dxfFilter) }));

        private static ObjectId[] Select(string prompt, SelectionFilter filter)
        {
            var doc = Doc;
            FocusDrawing();
            using (doc.LockDocument())
            {
                var opt = new PromptSelectionOptions { MessageForAdding = prompt };
                var res = filter == null
                    ? doc.Editor.GetSelection(opt)
                    : doc.Editor.GetSelection(opt, filter);
                return res.Status == PromptStatus.OK ? res.Value.GetObjectIds() : null;
            }
        }

        private static string TextOf(DBObject o)
        {
            switch (o)
            {
                case DBText t: return t.TextString;
                case MText m: return m.Text;
                case MLeader ml when ml.ContentType == ContentType.MTextContent && ml.MText != null: return ml.MText.Text;
                case Dimension d:
                    var over = d.DimensionText;
                    return string.IsNullOrEmpty(over) || over == "<>" ? SpecCalculator.Fmt(d.Measurement, 3) : over.Replace("<>", SpecCalculator.Fmt(d.Measurement, 3));
                default: return "";
            }
        }

        private static double? NumberOf(DBObject o)
        {
            if (o is Dimension d && (string.IsNullOrEmpty(d.DimensionText) || d.DimensionText == "<>"))
                return Math.Round(d.Measurement, 3);
            return NumberParser.TryParse(TextOf(o), out var v) ? v : (double?)null;
        }

        private static void AddToCurrentSpace(Transaction tr, Database db, Entity e)
        {
            var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
            space.AppendEntity(e);
            tr.AddNewlyCreatedDBObject(e, true);
        }

        private static void AddText(Transaction tr, Database db, string s, Point3d at, double h, double rotation, string layer,
            TextHorizontalMode hm, TextVerticalMode vm)
        {
            var t = new DBText();
            t.SetDatabaseDefaults(db);
            t.TextString = s;
            t.Height = h;
            t.Rotation = rotation;
            t.Layer = layer;
            t.HorizontalMode = hm;
            t.VerticalMode = vm;
            if (hm == TextHorizontalMode.TextLeft && vm == TextVerticalMode.TextBase) t.Position = at;
            else t.AlignmentPoint = at;
            AddToCurrentSpace(tr, db, t);
            t.AdjustAlignment(db);
        }

        /// <summary>Слой с весом линий 0.15 — как в исходнике (007_ТЕКСТ, 008_ТАБЛИЦА).</summary>
        private static void EnsureLayer(Transaction tr, Database db, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(name)) return;
            lt.UpgradeOpen();
            var rec = new LayerTableRecord { Name = name, LineWeight = LineWeight.LineWeight015 };
            lt.Add(rec);
            tr.AddNewlyCreatedDBObject(rec, true);
        }

        private static Table NewTable(Database db, Point3d topLeft, int rows, double[] widths, double scale, ProjectSettings settings)
        {
            var t = new Table();
            t.SetDatabaseDefaults(db);
            t.TableStyle = db.Tablestyle;
            t.Position = topLeft;
            t.SetSize(rows, widths.Length);
            for (var c = 0; c < widths.Length; c++) t.Columns[c].Width = widths[c] * scale;
            var th = settings.TableTextHeight * scale;
            for (var r = 0; r < rows; r++)
            {
                t.Rows[r].Height = 8 * scale;
                for (var c = 0; c < widths.Length; c++)
                {
                    t.Cells[r, c].TextHeight = th;
                    t.Cells[r, c].Alignment = CellAlignment.MiddleCenter;
                }
            }
            return t;
        }

        private static void Title(Table t, string text, int cols)
        {
            Merge(t, 0, 0, 0, cols - 1);
            t.Cells[0, 0].TextString = text;
            t.Cells[0, 0].Alignment = CellAlignment.MiddleCenter;
        }

        private static void Section(Table t, int row, string text, int cols)
        {
            // заголовок раздела — в графе «Наименование»
            t.Cells[row, 2].TextString = text;
            t.Cells[row, 2].Alignment = CellAlignment.MiddleCenter;
        }

        private static void Cell(Table t, int r, int c, string text, CellAlignment align)
        {
            t.Cells[r, c].TextString = text ?? "";
            t.Cells[r, c].Alignment = align;
        }

        private static void Merge(Table t, int r1, int c1, int r2, int c2)
        {
            if (r1 == r2 && c1 == c2) return;
            try
            {
                t.MergeCells(CellRange.Create(t, r1, c1, r2, c2));
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                // строка титула в стиле таблицы может быть уже объединена
            }
        }
    }
}
