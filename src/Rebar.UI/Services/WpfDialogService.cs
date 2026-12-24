using System.Windows;
using System.Windows.Controls;

namespace Rebar.UI.Services
{
    /// <summary>Диалоги на WPF (MessageBox и небольшое окно ввода).</summary>
    public sealed class WpfDialogService : IDialogService
    {
        private const string Title = "Армирование";

        public void Info(string message) => MessageBox.Show(message, Title, MessageBoxButton.OK, MessageBoxImage.Information);

        public void Error(string message) => MessageBox.Show(message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);

        public bool Confirm(string message) =>
            MessageBox.Show(message, Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

        public string Prompt(string title, string label, string defaultValue)
        {
            var box = new TextBox { Text = defaultValue ?? "", Margin = new Thickness(0, 6, 0, 10), MinWidth = 240 };
            var ok = new Button { Content = "OK", IsDefault = true, Width = 80, Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = "Отмена", IsCancel = true, Width = 80 };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            var panel = new StackPanel { Margin = new Thickness(12) };
            panel.Children.Add(new TextBlock { Text = label });
            panel.Children.Add(box);
            panel.Children.Add(buttons);

            var w = new Window
            {
                Title = title,
                Content = panel,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false,
            };
            ok.Click += (s, e) => w.DialogResult = true;
            w.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            return w.ShowDialog() == true ? box.Text : null;
        }
    }
}
