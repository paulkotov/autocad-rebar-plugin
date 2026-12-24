using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Rebar.Core.Calc;
using Rebar.Core.Catalog;
using Rebar.Core.Model;
using Rebar.Core.Shapes;
using Rebar.UI.Mvvm;

namespace Rebar.UI.ViewModels
{
    public sealed class ShapeParamRow : ObservableObject
    {
        private readonly Action _changed;
        private string _text;

        public ShapeParamRow(ShapeParameter p, double value, Action changed)
        {
            Key = p.Key;
            Label = p.Label;
            _text = SpecCalculator.Fmt0(value);
            _changed = changed;
        }

        public string Key { get; }
        public string Label { get; }

        public string Text
        {
            get => _text;
            set { if (Set(ref _text, value)) _changed(); }
        }

        public bool TryGet(out double v) => NumberParser.TryParseInput(Text, out v);
    }

    /// <summary>
    /// Вкладка «Детали»: размеры хомутов, шпилек, лягушек, Г- и П-образных стержней;
    /// назначение позиции детали в текущей марке.
    /// </summary>
    public sealed class DetailsViewModel : ObservableObject
    {
        private readonly MainViewModel _main;
        private ShapeDefinition _shape;
        private ShapeResult _result;
        private string _countText = "1";
        private string _supportArea = "";
        private string _supportSpacing = "600x600";
        private string _error = "";

        public DetailsViewModel(MainViewModel main)
        {
            _main = main;
            AssignPositionCommand = new RelayCommand(AssignPosition, () => CanUse);
            DrawSketchCommand = new RelayCommand(DrawSketch, () => CanUse);
            InsertRowCommand = new RelayCommand(InsertRow, () => CanUse);
            PickParamCommand = new RelayCommand(p => PickParam(p as ShapeParamRow));
            CountSupportsCommand = new RelayCommand(CountSupports);
            Shape = ShapeLibrary.All[0];
        }

        public MainViewModel Main => _main;
        public IReadOnlyList<ShapeDefinition> Shapes => ShapeLibrary.All;
        public ObservableCollection<ShapeParamRow> Parameters { get; } = new ObservableCollection<ShapeParamRow>();
        public IReadOnlyList<string> SupportSpacings => ShapeLibrary.SupportsPerSquareMeter.Keys.ToList();

        public ICommand AssignPositionCommand { get; }
        public ICommand DrawSketchCommand { get; }
        public ICommand InsertRowCommand { get; }
        public ICommand PickParamCommand { get; }
        public ICommand CountSupportsCommand { get; }

        public ShapeDefinition Shape
        {
            get => _shape;
            set
            {
                if (value == null || !Set(ref _shape, value)) return;
                LoadParameters(value, null);
                OnPropertyChanged(nameof(IsFrog));
            }
        }

        public bool IsFrog => Shape?.Id == "frog";

        public string CountText { get => _countText; set { if (Set(ref _countText, value)) Recalculate(); } }
        public string SupportArea { get => _supportArea; set => Set(ref _supportArea, value); }
        public string SupportSpacing { get => _supportSpacing; set => Set(ref _supportSpacing, value); }

        public double LengthMm => _result?.LengthMm ?? 0;
        public string Segments => _result == null ? "" : string.Join(" · ", _result.SegmentLabels.Where(s => s != null));
        public double UnitMass { get; private set; }
        public double TotalMass { get; private set; }
        public string Error { get => _error; private set => Set(ref _error, value); }
        public string Warning => _result?.Warning ?? "";
        public bool CanUse => _result != null && string.IsNullOrEmpty(Error) && LengthMm > 0;

        /// <summary>Эскиз для превью в координатах холста SketchLayout.Width × Height.</summary>
        public Geometry SketchGeometry { get; private set; }
        /// <summary>Подписи участков: «b1 = 300», «h/2 = 96».</summary>
        public IReadOnlyList<SketchLabel> SketchLabels { get; private set; } = new List<SketchLabel>();
        /// <summary>Расшифровка обозначений под эскизом.</summary>
        public string SketchLegend => _result?.Legend ?? "";

        public void Recalculate()
        {
            if (Shape == null) return;
            var values = new Dictionary<string, double>();
            var bad = Parameters.FirstOrDefault(p => !p.TryGet(out _));
            if (bad != null)
            {
                Error = $"Неверное значение: {bad.Label}";
                _result = null;
            }
            else
            {
                foreach (var p in Parameters)
                {
                    p.TryGet(out var v);
                    values[p.Key] = v;
                }
                _result = Shape.Compute(values);
                Error = NumberParser.TryParseInput(CountText, out var n) && n >= 1 ? "" : "Введите количество";
            }

            var m = RebarCatalog.MassPerMeterKg(_main.SelectedDiameter);
            UnitMass = SpecCalculator.Round3(m * LengthMm / 1000.0);
            TotalMass = NumberParser.TryParseInput(CountText, out var cnt) ? SpecCalculator.Round2(UnitMass * Math.Round(cnt)) : 0;
            var (geometry, labels) = SketchLayout.Build(_result);
            SketchGeometry = geometry;
            SketchLabels = labels;

            OnPropertyChanged(nameof(LengthMm));
            OnPropertyChanged(nameof(Segments));
            OnPropertyChanged(nameof(UnitMass));
            OnPropertyChanged(nameof(TotalMass));
            OnPropertyChanged(nameof(Warning));
            OnPropertyChanged(nameof(CanUse));
            OnPropertyChanged(nameof(SketchGeometry));
            OnPropertyChanged(nameof(SketchLabels));
            OnPropertyChanged(nameof(SketchLegend));
        }

        /// <summary>Открыть существующую позицию-деталь для правки.</summary>
        public void Load(Position p)
        {
            var shape = ShapeLibrary.Find(p.ShapeId);
            if (shape == null) return;
            _shape = shape;
            OnPropertyChanged(nameof(Shape));
            OnPropertyChanged(nameof(IsFrog));
            LoadParameters(shape, p.ShapeParams.ToDictionary(x => x.Key, x => x.Value));
            _main.SelectedClass = RebarCatalog.FindClass(p.ClassName) ?? RebarCatalog.Default;
            _main.SelectedDiameter = p.Diameter;
            CountText = p.Count.ToString();
        }

        private void LoadParameters(ShapeDefinition shape, IDictionary<string, double> values)
        {
            Parameters.Clear();
            foreach (var sp in shape.Parameters)
            {
                var v = values != null && values.TryGetValue(sp.Key, out var x) ? x : sp.Default;
                Parameters.Add(new ShapeParamRow(sp, v, Recalculate));
            }
            Recalculate();
        }

        private Position BuildPosition(int number) => new Position
        {
            Number = number,
            Kind = PositionKind.Detail,
            ClassName = _main.SelectedClass.Name,
            Diameter = _main.SelectedDiameter,
            LengthMm = LengthMm,
            Count = NumberParser.TryParseInput(CountText, out var n) ? Math.Max(1, (int)Math.Round(n)) : 1,
            ShapeId = Shape.Id,
            ShapeParams = Parameters.Select(p => { p.TryGet(out var v); return new ShapeParamValue(p.Key, v); }).ToList(),
            Note = Shape.Name,
        };

        /// <summary>Такая же деталь (форма, размеры, класс, Ø) уже есть в марке?</summary>
        private Position FindSame(Position candidate)
        {
            var mark = _main.SelectedMark;
            if (mark == null) return null;
            return mark.Positions.FirstOrDefault(p =>
                p.Kind == PositionKind.Detail &&
                p.ShapeId == candidate.ShapeId &&
                p.Diameter == candidate.Diameter &&
                p.ClassName == candidate.ClassName &&
                p.ShapeParams.Count == candidate.ShapeParams.Count &&
                p.ShapeParams.All(a => candidate.ShapeParams.Any(b => b.Key == a.Key && Math.Abs(b.Value - a.Value) < 0.5)));
        }

        /// <summary>
        /// Назначить позицию детали в текущей марке. Если такая деталь уже есть — предлагается взять её номер
        /// (номер позиции в марке уникален, одинаковые детали не дублируются).
        /// </summary>
        private Position AssignPositionCore()
        {
            var mark = _main.SelectedMark;
            if (mark == null) return null;
            var candidate = BuildPosition(_main.PositionNumber);
            var same = FindSame(candidate);
            if (same != null && same.Number != candidate.Number)
            {
                if (_main.Dialogs.Confirm($"Такая деталь уже есть в марке «{mark.Name}» — поз. {same.Number}.\n" +
                                          $"Использовать поз. {same.Number} (количество станет {candidate.Count})?"))
                {
                    candidate.Number = same.Number;
                    _main.PositionNumber = same.Number;
                }
            }
            return _main.CommitPosition(candidate) ? candidate : null;
        }

        private void AssignPosition()
        {
            var p = AssignPositionCore();
            if (p != null) _main.AdvanceNumber();
        }

        private void InsertRow()
        {
            var p = AssignPositionCore();
            if (p == null) return;
            _main.Run(() =>
            {
                if (_main.Cad.InsertSpecRow(SpecRowText.From(p, _main.Settings.UseLegacyNames), _main.Spec.Flags, _main.Settings, _main.Scale))
                    _main.AdvanceNumber();
            });
        }

        private void DrawSketch()
        {
            var p = _main.SelectedMark?.FindPosition(_main.PositionNumber);
            if (p == null || p.Kind != PositionKind.Detail || p.ShapeId != Shape.Id)
                p = BuildPosition(_main.PositionNumber);
            _main.Run(() => _main.Cad.DrawDetailSketch(_result, p, _main.Settings, _main.Scale));
        }

        private void PickParam(ShapeParamRow row)
        {
            if (row == null) return;
            _main.Run(() =>
            {
                var v = _main.Cad.PickNumber($"{row.Label}: выберите размер или текст");
                if (v.HasValue) row.Text = SpecCalculator.Fmt0(Math.Round(v.Value));
            });
        }

        /// <summary>Количество лягушек по площади и шагу установки (как ComboBox12 исходника).</summary>
        private void CountSupports()
        {
            if (!NumberParser.TryParseInput(SupportArea, out var s) || s <= 0)
            {
                _main.Dialogs.Error("Введите площадь, м²");
                return;
            }
            if (!ShapeLibrary.SupportsPerSquareMeter.TryGetValue(SupportSpacing ?? "", out var perM2)) return;
            CountText = ((int)Math.Ceiling(s * perM2)).ToString();
        }
    }
}
