using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Rebar.Core.Calc;
using Rebar.Core.Catalog;
using Rebar.Core.Model;
using Rebar.UI.Mvvm;
using Rebar.UI.Services;

namespace Rebar.UI.ViewModels
{
    /// <summary>Строка таблицы позиций марки.</summary>
    public sealed class PositionRow
    {
        public PositionRow(Position p, bool legacy)
        {
            Model = p;
            var row = SpecRowText.From(p, legacy);
            Number = p.Number;
            Kind = KindName(p.Kind);
            Name = row.Name;
            Count = row.Count;
            UnitMass = row.UnitMass;
            TotalMass = row.TotalMass;
            Note = row.Note;
        }

        public Position Model { get; }
        public int Number { get; }
        public string Kind { get; }
        public string Name { get; }
        public string Count { get; }
        public string UnitMass { get; }
        public string TotalMass { get; }
        public string Note { get; }

        public static string KindName(PositionKind k)
        {
            switch (k)
            {
                case PositionKind.Pieces: return "шт.";
                case PositionKind.Linear: return "п.м.";
                case PositionKind.Area: return "по S";
                case PositionKind.Mesh: return "сетка";
                case PositionKind.Detail: return "деталь";
                default: return "";
            }
        }
    }

    /// <summary>Вкладка «Позиции»: установка выносок позиций на элементы.</summary>
    public sealed class PositionsViewModel : ObservableObject
    {
        private readonly MainViewModel _main;
        private PositionRow _selected;
        private bool _withStep;
        private string _step = RebarCatalog.Steps[0];
        private bool _withDiameter = true;
        private bool _autoIncrement = true;

        public PositionsViewModel(MainViewModel main)
        {
            _main = main;
            PlaceLeaderCommand = new RelayCommand(PlaceLeader);
            PickFromDrawingCommand = new RelayCommand(PickFromDrawing);
            DeleteCommand = new RelayCommand(Delete, () => Selected != null);
            UseSelectedCommand = new RelayCommand(UseSelected, () => Selected != null);
        }

        public MainViewModel Main => _main;
        public ObservableCollection<PositionRow> Items { get; } = new ObservableCollection<PositionRow>();
        public System.Collections.Generic.IReadOnlyList<string> Steps => RebarCatalog.Steps;

        public ICommand PlaceLeaderCommand { get; }
        public ICommand PickFromDrawingCommand { get; }
        public ICommand DeleteCommand { get; }
        public ICommand UseSelectedCommand { get; }

        public PositionRow Selected { get => _selected; set => Set(ref _selected, value); }

        /// <summary>Флажок «шаг» исходника: добавить шаг во вторую строку выноски.</summary>
        public bool WithStep { get => _withStep; set => Set(ref _withStep, value); }
        public string Step { get => _step; set => Set(ref _step, value); }
        public bool WithDiameter { get => _withDiameter; set => Set(ref _withDiameter, value); }
        public bool AutoIncrement { get => _autoIncrement; set => Set(ref _autoIncrement, value); }

        public string MarkTotal
        {
            get
            {
                var m = _main.SelectedMark;
                if (m == null) return "";
                return $"Позиций: {m.Positions.Count}   Масса марки: {SpecCalculator.Fmt(m.Positions.Sum(p => p.TotalMass))} кг";
            }
        }

        public void Refresh()
        {
            var keep = Selected?.Number;
            Items.Clear();
            var mark = _main.SelectedMark;
            if (mark != null)
                foreach (var p in mark.Positions.OrderBy(p => p.Number))
                    Items.Add(new PositionRow(p, _main.Settings.UseLegacyNames));
            Selected = Items.FirstOrDefault(r => r.Number == keep);
            OnPropertyChanged(nameof(MarkTotal));
        }

        /// <summary>Текст второй строки выноски по флажкам: «Ø12 А500С шаг 200».</summary>
        public string BuildSubText(Position p)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (WithDiameter && p != null)
            {
                var cls = (RebarCatalog.FindClass(p.ClassName) ?? RebarCatalog.Default).DisplayName(_main.Settings.UseLegacyNames);
                parts.Add("%%c" + p.Diameter + cls);
            }
            if (WithStep && !string.IsNullOrWhiteSpace(Step)) parts.Add(Step.Trim());
            return string.Join(" ", parts);
        }

        private void PlaceLeader()
        {
            var mark = _main.SelectedMark;
            if (mark == null) return;
            var number = _main.PositionNumber;
            var position = mark.FindPosition(number);
            if (position == null)
            {
                if (!_main.Dialogs.Confirm(
                        $"Позиции {number} ещё нет в марке «{mark.Name}».\n" +
                        $"Создать её с текущими параметрами (Ø{_main.SelectedDiameter} {_main.SelectedClass.Name})? " +
                        "Длину и количество можно будет задать на вкладке «Спецификации».")) return;
                position = _main.NewPositionFromHeader(PositionKind.Pieces);
                if (!_main.CommitPosition(position)) return;
            }

            _main.Run(() =>
            {
                var options = new LeaderOptions { SubText = BuildSubText(position) };
                if (_main.Cad.PlaceLeader(mark, position, options, _main.Settings, _main.Scale))
                {
                    _main.Status = $"Выноска поз. {number} ({mark.Name}) установлена.";
                    if (AutoIncrement) _main.AdvanceNumber();
                }
            });
        }

        private void PickFromDrawing()
        {
            _main.Run(() =>
            {
                var r = _main.Cad.PickPositionLeader();
                if (r == null) return;
                var mark = _main.Project.ResolveMark(r.MarkId, r.MarkName);
                if (mark == null)
                {
                    _main.Dialogs.Error($"Конструкция «{r.MarkName}» этой выноски не найдена в данных чертежа.");
                    return;
                }
                _main.SelectedMark = mark;
                _main.PositionNumber = r.Number;
                Selected = Items.FirstOrDefault(i => i.Number == r.Number);
                if (Selected != null) UseSelected();
                _main.Status = $"Выбрана поз. {r.Number} марки «{mark.Name}».";
            });
        }

        /// <summary>Подставить параметры выбранной позиции в шапку (номер, класс, Ø).</summary>
        private void UseSelected()
        {
            var p = Selected?.Model;
            if (p == null) return;
            _main.PositionNumber = p.Number;
            _main.SelectedClass = RebarCatalog.FindClass(p.ClassName) ?? RebarCatalog.Default;
            _main.SelectedDiameter = p.Diameter;
        }

        private void Delete()
        {
            var mark = _main.SelectedMark;
            var p = Selected?.Model;
            if (mark == null || p == null) return;
            if (!_main.Dialogs.Confirm($"Удалить поз. {p.Number} из марки «{mark.Name}»? Выноски на чертеже останутся.")) return;
            mark.Positions.Remove(p);
            _main.Save();
            Refresh();
        }
    }
}
