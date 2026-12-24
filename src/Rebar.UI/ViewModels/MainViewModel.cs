using System;
using System.Collections.Generic;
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
    /// <summary>
    /// Палитра целиком: шапка (марка, класс, Ø, масштаб, номер позиции) и четыре вкладки.
    /// </summary>
    public sealed class MainViewModel : ObservableObject
    {
        private RebarProject _project;
        private Mark _selectedMark;
        private RebarClass _selectedClass = RebarCatalog.Default;
        private int _selectedDiameter = 12;
        private string _scaleText = "100";
        private int _positionNumber = 1;
        private string _status = "";
        private int _selectedTab;

        public MainViewModel(ICadService cad, IDialogService dialogs)
        {
            Cad = cad;
            Dialogs = dialogs;

            Positions = new PositionsViewModel(this);
            Spec = new SpecViewModel(this);
            Details = new DetailsViewModel(this);
            Count = new CountViewModel(this);

            NewMarkCommand = new RelayCommand(NewMark);
            RenameMarkCommand = new RelayCommand(RenameMark, () => SelectedMark != null);
            DeleteMarkCommand = new RelayCommand(DeleteMark, () => SelectedMark != null && Marks.Count > 1);
            ScaleFromDrawingCommand = new RelayCommand(() => Run(() => Scale = Cad.GetDrawingScale()));
            NextNumberCommand = new RelayCommand(() => PositionNumber = SelectedMark?.NextFreeNumber() ?? 1);
            ResetNumberCommand = new RelayCommand(() => PositionNumber = 1);

            LoadProject(RebarProject.CreateDefault());
        }

        public ICadService Cad { get; }
        public IDialogService Dialogs { get; }

        public PositionsViewModel Positions { get; }
        public SpecViewModel Spec { get; }
        public DetailsViewModel Details { get; }
        public CountViewModel Count { get; }

        public RebarProject Project => _project;
        public ProjectSettings Settings => _project.Settings;

        public ObservableCollection<Mark> Marks { get; } = new ObservableCollection<Mark>();
        public IReadOnlyList<string> ConstructionTypes => RebarCatalog.ConstructionTypes;
        public IReadOnlyList<RebarClass> Classes => RebarCatalog.Classes;
        public IReadOnlyList<int> Diameters => RebarCatalog.Diameters;

        public ICommand NewMarkCommand { get; }
        public ICommand RenameMarkCommand { get; }
        public ICommand DeleteMarkCommand { get; }
        public ICommand ScaleFromDrawingCommand { get; }
        public ICommand NextNumberCommand { get; }
        public ICommand ResetNumberCommand { get; }

        public int SelectedTab { get => _selectedTab; set => Set(ref _selectedTab, value); }

        public Mark SelectedMark
        {
            get => _selectedMark;
            set
            {
                if (!Set(ref _selectedMark, value)) return;
                if (_project != null) _project.CurrentMarkId = value?.Id;
                OnPropertyChanged(nameof(MarkType));
                OnPropertyChanged(nameof(MarkConcrete));
                PositionNumber = value?.NextFreeNumber() ?? 1;
                Positions.Refresh();
            }
        }

        public string MarkType
        {
            get => SelectedMark?.ConstructionType;
            set
            {
                if (SelectedMark == null || SelectedMark.ConstructionType == value) return;
                SelectedMark.ConstructionType = value;
                OnPropertyChanged();
                Save();
            }
        }

        public string MarkConcrete
        {
            get => SelectedMark?.ConcreteClass;
            set
            {
                if (SelectedMark == null || SelectedMark.ConcreteClass == value) return;
                SelectedMark.ConcreteClass = value;
                OnPropertyChanged();
                Save();
            }
        }

        public RebarClass SelectedClass
        {
            get => _selectedClass;
            set
            {
                if (Set(ref _selectedClass, value ?? RebarCatalog.Default)) ParametersChanged();
            }
        }

        public int SelectedDiameter
        {
            get => _selectedDiameter;
            set
            {
                if (!Set(ref _selectedDiameter, value)) return;
                OnPropertyChanged(nameof(MassPerMeter));
                ParametersChanged();
            }
        }

        /// <summary>Масса 1 п.м. выбранного Ø (в исходнике — крупная цифра «m»).</summary>
        public double MassPerMeter => RebarCatalog.MassPerMeterKg(SelectedDiameter);

        public bool UseLegacyNames
        {
            get => Settings.UseLegacyNames;
            set
            {
                if (Settings.UseLegacyNames == value) return;
                Settings.UseLegacyNames = value;
                OnPropertyChanged();
                Positions.Refresh();
                Save();
            }
        }

        public string ScaleText
        {
            get => _scaleText;
            set
            {
                if (Set(ref _scaleText, value)) OnPropertyChanged(nameof(Scale));
            }
        }

        public double Scale
        {
            get => NumberParser.TryParseInput(_scaleText, out var v) && v > 0 ? v : 1;
            set => ScaleText = SpecCalculator.Fmt(value, 4);
        }

        /// <summary>Текущий номер позиции (поле «поз.» исходника).</summary>
        public int PositionNumber
        {
            get => _positionNumber;
            set
            {
                if (!Set(ref _positionNumber, Math.Max(1, value))) return;
                OnPropertyChanged(nameof(PositionNumberExists));
            }
        }

        public bool PositionNumberExists => SelectedMark?.FindPosition(PositionNumber) != null;

        public string Status { get => _status; set => Set(ref _status, value); }

        /// <summary>Подменяет проект (при открытии палитры и смене активного чертежа).</summary>
        public void LoadProject(RebarProject project)
        {
            _project = project ?? RebarProject.CreateDefault();
            if (_project.Marks.Count == 0) _project.Marks.Add(new Mark { Name = "К-1" });
            foreach (var p in _project.Marks.SelectMany(m => m.Positions)) SpecCalculator.Recalculate(p);

            Marks.Clear();
            foreach (var m in _project.Marks) Marks.Add(m);
            _selectedMark = null;
            SelectedMark = _project.FindMark(_project.CurrentMarkId) ?? _project.Marks[0];
            OnPropertyChanged(nameof(UseLegacyNames));
            OnPropertyChanged(nameof(Settings));
        }

        public void Save()
        {
            try
            {
                Cad.SaveProject(_project);
            }
            catch (Exception ex)
            {
                Dialogs.Error("Не удалось сохранить данные в чертёж: " + ex.Message);
            }
        }

        /// <summary>Выполнить действие с чертежом; ошибки показываются пользователю, а не глотаются.</summary>
        public void Run(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Dialogs.Error(ex.Message);
            }
        }

        /// <summary>
        /// Записывает позицию в текущую марку. Номер уникален внутри марки: при совпадении спрашиваем,
        /// заменить ли существующую позицию.
        /// </summary>
        public bool CommitPosition(Position position)
        {
            if (SelectedMark == null) return false;
            SpecCalculator.Recalculate(position);
            var existing = SelectedMark.FindPosition(position.Number);
            if (existing != null)
            {
                if (!Dialogs.Confirm($"Позиция {position.Number} уже есть в марке «{SelectedMark.Name}». Заменить её?"))
                    return false;
                SelectedMark.Positions[SelectedMark.Positions.IndexOf(existing)] = position;
            }
            else
            {
                SelectedMark.Positions.Add(position);
                SelectedMark.Positions.Sort((a, b) => a.Number.CompareTo(b.Number));
            }
            Save();
            Positions.Refresh();
            OnPropertyChanged(nameof(PositionNumberExists));
            Status = $"Поз. {position.Number} записана в марку «{SelectedMark.Name}».";
            return true;
        }

        /// <summary>После вставки строки или выноски номер переходит на следующий свободный.</summary>
        public void AdvanceNumber()
        {
            if (SelectedMark == null) return;
            var n = PositionNumber + 1;
            while (SelectedMark.FindPosition(n) != null) n++;
            PositionNumber = n;
        }

        public Position NewPositionFromHeader(PositionKind kind) => new Position
        {
            Number = PositionNumber,
            Kind = kind,
            ClassName = SelectedClass.Name,
            Diameter = SelectedDiameter,
            Diameter2 = SelectedDiameter,
        };

        private void ParametersChanged()
        {
            Spec.Recalculate();
            Details.Recalculate();
        }

        private void NewMark()
        {
            var name = Dialogs.Prompt("Новая марка", "Марка конструкции (например, К-2):", SuggestMarkName());
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            if (Marks.Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                Dialogs.Error($"Марка «{name}» уже есть.");
                return;
            }
            var mark = new Mark { Name = name, ConstructionType = SelectedMark?.ConstructionType ?? "Колонна", ConcreteClass = SelectedMark?.ConcreteClass ?? "В25" };
            _project.Marks.Add(mark);
            Marks.Add(mark);
            SelectedMark = mark;
            Save();
        }

        private void RenameMark()
        {
            var name = Dialogs.Prompt("Переименовать марку", "Новое имя марки:", SelectedMark.Name);
            if (string.IsNullOrWhiteSpace(name) || name.Trim() == SelectedMark.Name) return;
            name = name.Trim();
            if (Marks.Any(m => m != SelectedMark && string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                Dialogs.Error($"Марка «{name}» уже есть.");
                return;
            }
            var mark = SelectedMark;
            mark.Name = name;
            // обновить отображение в ComboBox
            var index = Marks.IndexOf(mark);
            Marks.RemoveAt(index);
            Marks.Insert(index, mark);
            SelectedMark = mark;
            Save();
            Run(() =>
            {
                var updated = Cad.UpdateMarkName(mark);
                Status = $"Марка переименована в «{name}». Обновлено выносок на чертеже: {updated}.";
            });
        }

        private void DeleteMark()
        {
            var mark = SelectedMark;
            var msg = mark.Positions.Count == 0
                ? $"Удалить марку «{mark.Name}»?"
                : $"Удалить марку «{mark.Name}» и её позиции ({mark.Positions.Count} шт.)? Выноски на чертеже останутся.";
            if (!Dialogs.Confirm(msg)) return;
            _project.Marks.Remove(mark);
            Marks.Remove(mark);
            SelectedMark = Marks.FirstOrDefault();
            Save();
        }

        private string SuggestMarkName()
        {
            var baseName = SelectedMark?.Name ?? "К-1";
            var dash = baseName.LastIndexOf('-');
            if (dash >= 0 && int.TryParse(baseName.Substring(dash + 1), out var n))
            {
                var prefix = baseName.Substring(0, dash + 1);
                while (Marks.Any(m => m.Name == prefix + n)) n++;
                return prefix + n;
            }
            return baseName + "-2";
        }
    }
}
