using System.Windows;
using GhostSocket.Core;

namespace GhostSocket.App;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        Velopack.VelopackApp.Build().Run();
        base.OnStartup(e);
        VaultStore.Shared.BindToNodeResolver();
    }
}
