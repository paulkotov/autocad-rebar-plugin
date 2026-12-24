using System.Globalization;
using System.Text.RegularExpressions;

namespace Rebar.Core.Calc
{
    /// <summary>
    /// Извлекает число из текста чертежа. Исходный макрос удалял все буквы и склеивал оставшиеся цифры,
    /// поэтому «2Ø12» превращалось в 212. Здесь: форматирование MText снимается, обозначение диаметра
    /// (Ø12, %%c12) игнорируется, при наличии «=» берётся значение после последнего «=».
    /// </summary>
    public static class NumberParser
    {
        private static readonly Regex MTextCodes = new Regex(@"\\[A-Za-z][^;\\{}]*;", RegexOptions.Compiled);
        private static readonly Regex MTextBreaks = new Regex(@"\\[Pp~]", RegexOptions.Compiled);
        private static readonly Regex Diameter = new Regex(@"(%%[cC]|[ØøΦ⌀∅])\s*\d+(?:[.,]\d+)?", RegexOptions.Compiled);
        /// <summary>Обозначения классов арматуры: А500С, A400, В500С, Вр-I, А-III — их цифры не являются значением.</summary>
        private static readonly Regex RebarClass = new Regex(@"[АAВB][рp]?\s*-?\s*(?:\d{3}[СCсcНH]?|[IV]{1,4})(?!\d)", RegexOptions.Compiled);
        private static readonly Regex Number =new Regex(@"[-−]?\d+(?:[.,]\d+)?", RegexOptions.Compiled);

        public static string CleanText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var s = MTextCodes.Replace(raw, "");
            s = MTextBreaks.Replace(s, " ");
            s = s.Replace("{", "").Replace("}", "").Replace("\\U+2205", "Ø").Replace("\\U+00D8", "Ø");
            return s.Trim();
        }

        public static bool TryParse(string raw, out double value)
        {
            value = 0;
            var s = CleanText(raw);
            if (s.Length == 0) return false;

            var eq = s.LastIndexOf('=');
            if (eq >= 0 && eq < s.Length - 1) s = s.Substring(eq + 1);

            s = Diameter.Replace(s, " ");
            s = RebarClass.Replace(s, " ");
            var m = Number.Match(s);
            if (!m.Success) return false;

            var token = m.Value.Replace('−', '-').Replace(',', '.');
            return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>Разбор числа, введённого пользователем (запятая или точка).</summary>
        public static bool TryParseInput(string text, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            return double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }
}
