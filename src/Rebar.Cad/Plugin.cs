using System;
using System.Drawing;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using Rebar.Core.Model;
using Rebar.UI.Services;
using Rebar.UI.ViewModels;
using Rebar.UI.Views;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: ExtensionApplication(typeof(Rebar.Cad.Plugin))]
[assembly: CommandClass(typeof(Rebar.Cad.Commands))]

namespace Rebar.Cad
{
    public sealed class Plugin : IExtensionApplication
    {
        public void Initialize()
        {
            AcApp.DocumentManager.DocumentActivated += (s, e) => RebarPalette.OnDocumentActivated(e.Document);
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            doc?.Editor.WriteMessage("\nАрмирование загружено. Команда: ARM\n");
        }

        public void Terminate() { }
    }

    public sealed class Commands
    {
        /// <summary>Открыть палитру «Армирование» (имя команды — как у макроса исходника).</summary>
        [CommandMethod("ARM", CommandFlags.Session)]
        public void ShowPalette() => RebarPalette.Show();

        [CommandMethod("ARMIROVANIE", CommandFlags.Session)]
        public void ShowPaletteRu() => RebarPalette.Show();
    }

    /// <summary>Немодальная палитра: одна на сеанс, данные переключаются при смене активного чертежа.</summary>
    internal static class RebarPalette
    {
        private static PaletteSet _set;
        private static MainViewModel _vm;

        public static void Show()
        {
            if (_set == null)
            {
                _vm = new MainViewModel(new AcadCadService(), new WpfDialogService());
                var view = new MainView { DataContext = _vm };

                _set = new PaletteSet("Армирование", new Guid("6B0E3B9C-2F1D-4F55-9C7B-5A1E7D3C2B10"))
                {
                    Style = PaletteSetStyles.ShowCloseButton | PaletteSetStyles.ShowAutoHideButton | PaletteSetStyles.ShowPropertiesMenu,
                    MinimumSize = new Size(360, 520),
                    DockEnabled = DockSides.Left | DockSides.Right,
                };
                _set.AddVisual("Армирование", view);
                _set.Size = new Size(400, 760);
                Reload(AcApp.DocumentManager.MdiActiveDocument);
            }
            _set.Visible = true;
        }

        public static void OnDocumentActivated(Document doc)
        {
            if (_set != null && doc != null) Reload(doc);
        }

        private static void Reload(Document doc)
        {
            if (_vm == null || doc == null) return;
            RebarProject project = null;
            try
            {
                project = DwgStore.Load(doc);
            }
            catch (System.Exception ex)
            {
                doc.Editor.WriteMessage("\nАрмирование: не удалось прочитать данные чертежа: " + ex.Message);
            }
            _vm.LoadProject(project ?? RebarProject.CreateDefault());
            try
            {
                _vm.Scale = new AcadCadService().GetDrawingScale();
            }
            catch
            {
                // масштаб не критичен — остаётся введённый
            }
        }
    }
}
