using System.Collections.Generic;
using Rebar.Core.Calc;
using Rebar.Core.Model;
using Rebar.Core.Shapes;

namespace Rebar.UI.Services
{
    /// <summary>Текст, выбранный на чертеже (вкладка «Подсчёт»).</summary>
    public sealed class PickedText
    {
        public string Text { get; set; }
        public double? Value { get; set; }
        public string Handle { get; set; }
    }

    /// <summary>Ссылка на позицию, хранящаяся в выноске.</summary>
    public sealed class PositionRef
    {
        public string MarkId { get; set; }
        /// <summary>Имя конструкции из блока; по нему марка находится, если Id чужой (выноска из другого чертежа).</summary>
        public string MarkName { get; set; }
        public int Number { get; set; }
    }

    /// <summary>Что выводить в строке спецификации, вставляемой по точке (флажки исходника).</summary>
    public sealed class SpecRowFlags
    {
        public bool Position { get; set; } = true;
        public bool Gost { get; set; } = true;
        public bool Diameter { get; set; } = true;
        public bool Length { get; set; } = true;
        public bool Count { get; set; } = true;
    }

    public sealed class LeaderOptions
    {
        /// <summary>Вторая строка выноски, например «Ø12 А500С шаг 200»; пусто — только номер.</summary>
        public string SubText { get; set; }
    }

    /// <summary>Всё, что ViewModel просит у AutoCAD. Методы возвращают null/false, если пользователь отменил выбор.</summary>
    public interface ICadService
    {
        /// <summary>Масштаб по DIMSCALE или масштабу активного видового экрана (как GetScale в исходнике).</summary>
        double GetDrawingScale();

        double? PickNumber(string prompt);
        double? PickDistance();
        /// <summary>Сумма длин выбранных отрезков, полилиний, дуг и сплайнов, мм.</summary>
        double? PickCurvesLength();
        int? CountObjects();
        /// <summary>Площадь замкнутых полилиний / штриховок / кругов, м².</summary>
        double? PickAreaM2();
        IList<PickedText> SelectTexts();

        PositionRef PickPositionLeader();
        bool PlaceLeader(Mark mark, Position position, LeaderOptions options, ProjectSettings settings, double scale);
        /// <summary>Обновить имя конструкции внутри блоков-выносок марки (после переименования).</summary>
        int UpdateMarkName(Mark mark);
        bool InsertSpecRow(SpecRowText row, SpecRowFlags flags, ProjectSettings settings, double scale);
        bool DrawSpecTable(Mark mark, ProjectSettings settings, double scale);
        bool DrawSteelSummary(IList<Mark> marks, ProjectSettings settings, double scale);
        bool DrawDetailSketch(ShapeResult shape, Position position, ProjectSettings settings, double scale);

        void SaveProject(RebarProject project);
    }

    public interface IDialogService
    {
        void Info(string message);
        void Error(string message);
        bool Confirm(string message);
        string Prompt(string title, string label, string defaultValue);
    }
}
