using System.Linq;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Rebar.Core.Model;

namespace Rebar.Cad
{
    /// <summary>Хранение проекта (марки, позиции, настройки) в словаре именованных объектов чертежа.</summary>
    internal static class DwgStore
    {
        private const string Key = "REBAR_PROJECT";

        public static RebarProject Load(Document doc)
        {
            if (doc == null) return null;
            var db = doc.Database;
            using (doc.LockDocument())
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
                if (!nod.Contains(Key)) return null;
                var xr = (Xrecord)tr.GetObject(nod.GetAt(Key), OpenMode.ForRead);
                var sb = new StringBuilder();
                if (xr.Data != null)
                    foreach (var tv in xr.Data.AsArray().Where(t => t.TypeCode == (int)DxfCode.Text))
                        sb.Append((string)tv.Value);
                tr.Commit();
                try
                {
                    return ProjectSerializer.FromXml(sb.ToString());
                }
                catch
                {
                    // Повреждённые данные не должны блокировать работу: начинаем с пустого проекта
                    doc.Editor.WriteMessage("\nАрмирование: данные в чертеже повреждены, создан новый проект.");
                    return null;
                }
            }
        }

        public static void Save(Document doc, RebarProject project)
        {
            if (doc == null || project == null) return;
            var db = doc.Database;
            var xml = ProjectSerializer.ToXml(project);
            using (doc.LockDocument())
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForWrite);
                Xrecord xr;
                if (nod.Contains(Key))
                {
                    xr = (Xrecord)tr.GetObject(nod.GetAt(Key), OpenMode.ForWrite);
                }
                else
                {
                    xr = new Xrecord();
                    nod.SetAt(Key, xr);
                    tr.AddNewlyCreatedDBObject(xr, true);
                }
                var rb = new ResultBuffer();
                foreach (var chunk in ProjectSerializer.Chunk(xml))
                    rb.Add(new TypedValue((int)DxfCode.Text, chunk));
                xr.Data = rb;
                tr.Commit();
            }
        }
    }
}
