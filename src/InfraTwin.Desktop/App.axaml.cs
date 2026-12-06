using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using InfraTwin.Application;
using InfraTwin.Core;
using InfraTwin.Infrastructure;

namespace InfraTwin.Desktop;

public sealed partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }

    internal static WorkspaceViewModel CreateWorkspace() => new(
        new SimulationSession(new SimulationEngine(), TimeProvider.System),
        new DeterministicAnalysisService(), new JsonProjectStore());
}
