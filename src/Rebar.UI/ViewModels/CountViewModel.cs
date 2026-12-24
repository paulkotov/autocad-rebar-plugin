using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Rebar.Core.Calc;
using Rebar.UI.Mvvm;

namespace Rebar.UI.ViewModels
{
    public sealed class CountItem : ObservableObject
    {
        private bool _include = true;

        public string Text { get; set; }
        public double? Value { get; set; }
        public string ValueText => Value.HasValue ? SpecCalculator.Fmt(Value.Value, 3) : "—";
        public bool Include { get => _include; set => Set(ref _include, value); }
    }

    /// <summary>Вкладка «Подсчёт»: сумма чисел из выбранных текстов (как CommandButton233 исходника).</summary>
    public sealed class CountViewModel : ObservableObject
    {
        private readonly MainViewModel _main;
        private bool _append;

        public CountViewModel(MainViewModel main)
        {
            _main = main;
            SelectCommand = new RelayCommand(Select);
            ClearCommand = new RelayCommand(() => { Items.Clear(); Update(); });
            ToLengthCommand = new RelayCommand(() => { _main.Spec.LengthText = SpecCalculator.Fmt(Sum, 3); _main.SelectedTab = 1; }, () => Sum != 0);
            ToCountCommand = new RelayCommand(() => { _main.Spec.CountText = SpecCalculator.Fmt0(Sum); _main.SelectedTab = 1; }, () => Sum != 0);
            ToAreaCommand = new RelayCommand(() => { _main.Spec.AreaText = SpecCalculator.Fmt(Sum, 3); _main.SelectedTab = 1; }, () => Sum != 0);
            CopyCommand = new RelayCommand(() => Clipboard.SetText(SpecCalculator.Fmt(Sum, 3)));
            Items.CollectionChanged += (s, e) =>
            {
                if (e.NewItems != null)
                    foreach (CountItem i in e.NewItems) i.PropertyChanged += ItemChanged;
            };
        }

        public ObservableCollection<CountItem> Items { get; } = new ObservableCollection<CountItem>();

        public ICommand SelectCommand { get; }
        public ICommand ClearCommand { get; }
        public ICommand ToLengthCommand { get; }
        public ICommand ToCountCommand { get; }
        public ICommand ToAreaCommand { get; }
        public ICommand CopyCommand { get; }

        /// <summary>Добавлять к уже выбранным (иначе каждый выбор начинает подсчёт заново).</summary>
        public bool Append { get => _append; set => Set(ref _append, value); }

        public double Sum => System.Math.Round(Included.Sum(i => i.Value.Value), 3);
        public int CountWithNumbers => Included.Count();
        public int Skipped => Items.Count(i => !i.Value.HasValue);
        public string Average => CountWithNumbers == 0 ? "—" : SpecCalculator.Fmt(Sum / CountWithNumbers, 3);

        private System.Collections.Generic.IEnumerable<CountItem> Included => Items.Where(i => i.Include && i.Value.HasValue);

        private void ItemChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(CountItem.Include)) Update();
        }

        private void Select()
        {
            _main.Run(() =>
            {
                var picked = _main.Cad.SelectTexts();
                if (picked == null) return;
                if (!Append) Items.Clear();
                foreach (var t in picked)
                    Items.Add(new CountItem { Text = t.Text, Value = t.Value, Include = t.Value.HasValue });
                Update();
                _main.Status = $"Подсчёт: выбрано текстов {picked.Count}, сумма {SpecCalculator.Fmt(Sum, 3)}.";
            });
        }

        private void Update()
        {
            OnPropertyChanged(nameof(Sum));
            OnPropertyChanged(nameof(CountWithNumbers));
            OnPropertyChanged(nameof(Skipped));
            OnPropertyChanged(nameof(Average));
        }
    }
}
