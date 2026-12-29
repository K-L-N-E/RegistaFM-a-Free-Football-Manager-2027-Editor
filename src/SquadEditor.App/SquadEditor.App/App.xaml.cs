using System;
using System.Windows;
using System.Windows.Threading;

namespace SquadEditor.App;

public partial class App : Application
{
	protected override void OnStartup(StartupEventArgs e)
	{
		Loc.Instance.SetLanguage(AppSettings.Current.EffectiveLanguage);
		DispatcherUnhandledException += OnUnhandledException;
		AppDomain.CurrentDomain.UnhandledException += (_, a) => { if (a.ExceptionObject is Exception ex) ErrorLog.Write(ex); };
		base.OnStartup(e);
		// The editor uses its own theme; the resources of the old window are not needed.
		Resources = new Ui.Theme(AppSettings.Current.UiTheme);
		new Ui.EditorWindow().Show();
	}

	private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
	{
		ErrorLog.Write(e.Exception);
		MessageBox.Show(e.Exception + "\n\n" + ErrorLog.FilePath, Ui.Build.T("Beklenmeyen hata", "Unexpected error"), MessageBoxButton.OK, MessageBoxImage.Hand);
		e.Handled = true;
	}
}
