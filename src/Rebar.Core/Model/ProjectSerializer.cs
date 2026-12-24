using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Serialization;

namespace Rebar.Core.Model
{
    /// <summary>Сериализация проекта в XML (хранится в DWG кусками строк).</summary>
    public static class ProjectSerializer
    {
        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(RebarProject));

        public static string ToXml(RebarProject project)
        {
            var sb = new StringBuilder();
            using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = false, OmitXmlDeclaration = true }))
                Serializer.Serialize(w, project);
            return sb.ToString();
        }

        public static RebarProject FromXml(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml)) return null;
            using (var r = new StringReader(xml))
                return (RebarProject)Serializer.Deserialize(r);
        }

        /// <summary>Режет строку на куски (в XRecord строковые значения ограничены по длине).</summary>
        public static IEnumerable<string> Chunk(string s, int size = 250)
        {
            for (var i = 0; i < s.Length; i += size)
                yield return s.Substring(i, System.Math.Min(size, s.Length - i));
        }
    }
}
