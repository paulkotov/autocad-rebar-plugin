using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Rebar.Core.Calc;
using Rebar.Core.Catalog;
using Rebar.Core.Model;
using Rebar.UI.Mvvm;
using Rebar.UI.Services;

namespace Rebar.UI.ViewModels
{
    /// <summary>
    /// Вкладка «Спецификации»: расчёт строки (длина, количество, масса) с вводом параметров с чертежа,
    /// вставка строки по точке, построение таблиц из данных марок.
    /// </summary>
    public sealed class SpecViewModel : ObservableObject
    {
        private readonly MainViewModel _main;
        private int _mode;
        private string _lengthText = "";
        private string _countText = "1";
        private string _areaText = "";
        private string _stepText = "200";
        private double _stepFactor = 1;
        private string _layersText = "1";
        private int _diameter2 = 12;
        private string _step2Text = "200";
        private string _note = "";
        private bool _drawingValuesInMm = true;
        private string _multiplierText = "1";
        private double _accumulated;
        private bool _allMarks = true;
        private Position _preview;

        public SpecViewModel(MainViewModel main)
        {
            _main = main;
            Flags = new SpecRowFlags();

            PickLengthTextCommand = new RelayCommand(() => Pick(() => _main.Cad.PickNumber("Выберите размер или текст с длиной"), v => LengthText = FromDrawing(v)));
            PickLengthSumCommand = new RelayCommand(() => Pick(() => _main.Cad.PickCurvesLength(), v => LengthText = FromDrawing(v)));
            PickLengthPointsCommand = new RelayCommand(() => Pick(() => _main.Cad.PickDistance(), v => LengthText = FromDrawing(v)));
            PickCountTextCommand = new RelayCommand(() => Pick(() => _main.Cad.PickNumber("Выберите текст с количеством"), v => CountText = SpecCalculator.Fmt0(v)));
            CountObjectsCommand = new RelayCommand(() => Pick(() => _main.Cad.CountObjects(), v => CountText = v.ToString()));
            PickAreaCommand = new RelayCommand(() => Pick(() => _main.Cad.PickAreaM2(), v => AreaText = SpecCalculator.Fmt(v)));

            AddToTotalCommand = new RelayCommand(() => Accumulated = SpecCalculator.Round2(Accumulated + TotalMass * Multiplier));
            ResetTotalCommand = new RelayCommand(() => Accumulated = 0);
            ResetLengthCommand = new RelayCommand(() => LengthText = "");

            InsertRowCommand = new RelayCommand(InsertRow, () => IsValid);
            SaveToMarkCommand = new RelayCommand(SaveToMark, () => IsValid);
            LoadPositionCommand = new RelayCommand(LoadPosition, () => _main.PositionNumberExists);

            DrawSpecTableCommand = new RelayCommand(() => _main.Run(() =>
            {
                if (_main.SelectedMark == null || _main.SelectedMark.Positions.Count == 0)
                {
                    _main.Dialogs.Info("В текущей марке нет позиций.");
                    return;
                }
                if (_main.Cad.DrawSpecTable(_main.SelectedMark, _main.Settings, _main.Scale))
                    _main.Status = $"Спецификация марки «{_main.SelectedMark.Name}» построена.";
            }));
            DrawSteelSummaryCommand = new RelayCommand(() => _main.Run(() =>
            {
                var marks = AllMarks ? _main.Project.Marks.Where(m => m.Positions.Count > 0).ToList()
                                     : new List<Mark> { _main.SelectedMark };
                if (marks.Count == 0 || marks.All(m => m == null || m.Positions.Count == 0))
                {
                    _main.Dialogs.Info("Нет позиций для ведомости.");
                    return;
                }
                if (_main.Cad.DrawSteelSummary(marks, _main.Settings, _main.Scale))
                    _main.Status = "Ведомость расхода стали построена.";
            }));

            Recalculate();
        }

        public MainViewModel Main => _main;
        public SpecRowFlags Flags { get; }

        public ICommand PickLengthTextCommand { get; }
        public ICommand PickLengthSumCommand { get; }
        public ICommand PickLengthPointsCommand { get; }
        public ICommand PickCountTextCommand { get; }
        public ICommand CountObjectsCommand { get; }
        public ICommand PickAreaCommand { get; }
        public ICommand AddToTotalCommand { get; }
        public ICommand ResetTotalCommand { get; }
        public ICommand ResetLengthCommand { get; }
        public ICommand InsertRowCommand { get; }
        public ICommand SaveToMarkCommand { get; }
        public ICommand LoadPositionCommand { get; }
        public ICommand DrawSpecTableCommand { get; }
        public ICommand DrawSteelSummaryCommand { get; }

        public IReadOnlyList<int> Diameters => RebarCatalog.Diameters;
        public IReadOnlyList<double> StepFactors { get; } = new[] { 1.0, 0.5, 0.25 };

        /// <summary>0 — Арм.[мм], 1 — Арм.[п.м.], 2 — Арм.[S], 3 — Сетка.</summary>
        public int Mode
        {
            get => _mode;
            set
            {
                if (!Set(ref _mode, value)) return;
                OnPropertyChanged(nameof(LengthLabel));
                OnPropertyChanged(nameof(IsPieces));
                OnPropertyChanged(nameof(IsLinear));
                OnPropertyChanged(nameof(IsArea));
                OnPropertyChanged(nameof(IsMesh));
                OnPropertyChanged(nameof(UsesLength));
                OnPropertyChanged(nameof(UsesAreaInput));
                Recalculate();
            }
        }

        public PositionKind Kind => Mode switch
        {
            1 => PositionKind.Linear,
            2 => PositionKind.Area,
            3 => PositionKind.Mesh,
            _ => PositionKind.Pieces,
        };

        public bool IsPieces => Mode == 0;
        public bool IsLinear => Mode == 1;
        public bool IsArea => Mode == 2;
        public bool IsMesh => Mode == 3;
        public bool UsesLength => Mode == 0 || Mode == 1;
        public bool UsesAreaInput => Mode == 2 || Mode == 3;
        public string LengthLabel => Mode == 1 ? "длина, п.м." : "длина, мм";

        public string LengthText { get => _lengthText; set { if (Set(ref _lengthText, value)) Recalculate(); } }
        public string CountText { get => _countText; set { if (Set(ref _countText, value)) Recalculate(); } }
        public string AreaText { get => _areaText; set { if (Set(ref _areaText, value)) Recalculate(); } }
        public string StepText { get => _stepText; set { if (Set(ref _stepText, value)) Recalculate(); } }
        public double StepFactor { get => _stepFactor; set { if (Set(ref _stepFactor, value)) Recalculate(); } }
        public string LayersText { get => _layersText; set { if (Set(ref _layersText, value)) Recalculate(); } }
        public int Diameter2 { get => _diameter2; set { if (Set(ref _diameter2, value)) Recalculate(); } }
        public string Step2Text { get => _step2Text; set { if (Set(ref _step2Text, value)) Recalculate(); } }
        public string Note { get => _note; set => Set(ref _note, value); }

        /// <summary>Для п.м.: значения с чертежа в мм, делить на 1000 («коэфф. перевода = 1000» исходника).</summary>
        public bool DrawingValuesInMm { get => _drawingValuesInMm; set => Set(ref _drawingValuesInMm, value); }

        public string MultiplierText { get => _multiplierText; set { if (Set(ref _multiplierText, value)) OnPropertyChanged(nameof(Multiplier)); } }
        public double Multiplier => NumberParser.TryParseInput(MultiplierText, out var v) ? v : 1;

        /// <summary>«m общ.» исходника — накопленная масса.</summary>
        public double Accumulated { get => _accumulated; set => Set(ref _accumulated, value); }

        public bool AllMarks { get => _allMarks; set => Set(ref _allMarks, value); }

        public double UnitMass => _preview?.UnitMass ?? 0;
        public double TotalMass => _preview?.TotalMass ?? 0;
        public string ComputedInfo { get; private set; } = "";
        public string Error { get; private set; } = "";
        public bool IsValid => string.IsNullOrEmpty(Error);

        public void Recalculate()
        {
            _preview = BuildPosition(out var error);
            Error = error ?? "";
            ComputedInfo = _preview != null && (Kind == PositionKind.Area || Kind == PositionKind.Mesh)
                ? $"Lобщ = {SpecCalculator.Fmt0(_preview.LinearMeters)} п.м."
                : "";
            OnPropertyChanged(nameof(UnitMass));
            OnPropertyChanged(nameof(TotalMass));
            OnPropertyChanged(nameof(ComputedInfo));
            OnPropertyChanged(nameof(Error));
            OnPropertyChanged(nameof(IsValid));
        }

        private Position BuildPosition(out string error)
        {
            error = null;
            var p = _main.NewPositionFromHeader(Kind);
            p.Note = Note?.Trim() ?? "";
            switch (Kind)
            {
                case PositionKind.Pieces:
                    if (!Num(LengthText, out var l) || l <= 0) { error = "Введите длину, мм"; return null; }
                    if (!Num(CountText, out var n) || n < 1) { error = "Введите количество"; return null; }
                    p.LengthMm = Math.Round(l);
                    p.Count = (int)Math.Round(n);
                    break;
                case PositionKind.Linear:
                    if (!Num(LengthText, out var lm) || lm <= 0) { error = "Введите длину, п.м."; return null; }
                    p.LinearMeters = SpecCalculator.Round2(lm);
                    break;
                case PositionKind.Area:
                    if (!Num(AreaText, out var s) || s <= 0) { error = "Введите площадь, м²"; return null; }
                    if (!Num(StepText, out var st) || st <= 0) { error = "Введите шаг, мм"; return null; }
                    p.AreaM2 = s;
                    p.StepMm = st;
                    p.StepFactor = StepFactor;
                    p.Layers = Num(LayersText, out var layers) && layers >= 1 ? (int)layers : 1;
                    break;
                case PositionKind.Mesh:
                    if (!Num(AreaText, out var sm) || sm <= 0) { error = "Введите площадь, м²"; return null; }
                    if (!Num(StepText, out var s1) || s1 <= 0 || !Num(Step2Text, out var s2) || s2 <= 0) { error = "Введите шаги сетки"; return null; }
                    p.AreaM2 = sm;
                    p.StepMm = s1;
                    p.Step2Mm = s2;
                    p.Diameter2 = Diameter2;
                    break;
            }
            SpecCalculator.Recalculate(p);
            return p;
        }

        private static bool Num(string s, out double v) => NumberParser.TryParseInput(s, out v);

        private string FromDrawing(double mmOrValue) =>
            Mode == 1 && DrawingValuesInMm ? SpecCalculator.Fmt(mmOrValue / 1000.0, 3) : SpecCalculator.Fmt0(Math.Round(mmOrValue));

        private void Pick(Func<double?> pick, Action<double> apply) => _main.Run(() =>
        {
            var v = pick();
            if (v.HasValue) apply(v.Value);
        });

        private void InsertRow()
        {
            var p = BuildPosition(out _);
            if (p == null || !_main.CommitPosition(p)) return;
            _main.Run(() =>
            {
                var row = SpecRowText.From(p, _main.Settings.UseLegacyNames);
                if (_main.Cad.InsertSpecRow(row, Flags, _main.Settings, _main.Scale))
                    _main.AdvanceNumber();
            });
        }

        private void SaveToMark()
        {
            var p = BuildPosition(out _);
            if (p != null && _main.CommitPosition(p)) _main.AdvanceNumber();
        }

        /// <summary>Заполнить поля из существующей позиции с текущим номером (для правки).</summary>
        private void LoadPosition()
        {
            var p = _main.SelectedMark?.FindPosition(_main.PositionNumber);
            if (p == null) return;
            if (p.Kind == PositionKind.Detail)
            {
                _main.Details.Load(p);
                _main.SelectedTab = 2;
                return;
            }
            _main.SelectedClass = RebarCatalog.FindClass(p.ClassName) ?? RebarCatalog.Default;
            _main.SelectedDiameter = p.Diameter;
            Mode = p.Kind switch
            {
                PositionKind.Linear => 1,
                PositionKind.Area => 2,
                PositionKind.Mesh => 3,
                _ => 0,
            };
            Note = p.Note;
            switch (p.Kind)
            {
                case PositionKind.Pieces:
                    LengthText = SpecCalculator.Fmt0(p.LengthMm);
                    CountText = p.Count.ToString();
                    break;
                case PositionKind.Linear:
                    LengthText = SpecCalculator.Fmt(p.LinearMeters, 3);
                    break;
                case PositionKind.Area:
                    AreaText = SpecCalculator.Fmt(p.AreaM2);
                    StepText = SpecCalculator.Fmt0(p.StepMm);
                    StepFactor = p.StepFactor;
                    LayersText = p.Layers.ToString();
                    break;
                case PositionKind.Mesh:
                    AreaText = SpecCalculator.Fmt(p.AreaM2);
                    StepText = SpecCalculator.Fmt0(p.StepMm);
                    Step2Text = SpecCalculator.Fmt0(p.Step2Mm);
                    Diameter2 = p.Diameter2;
                    break;
            }
        }
    }
}
