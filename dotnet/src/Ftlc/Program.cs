[assembly: System.Runtime.Versioning.SupportedOSPlatform("linux")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Ftlc.Tests")]

#if PLUGINS
Ftlc.Plugins.Plugin.Use(new Ftlc.Data.Csv(), new Ftlc.Data.Json(), new Ftlc.Data.Toml());
#endif
Ftlc.Support.PhaseTimer.Mark("main");
using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
int rc = await Ftlc.Cli.Main.RunAsync(args, cancel.Token); Ftlc.Support.PhaseTimer.Mark("done"); Ftlc.Support.PhaseTimer.Dump(); return rc;
