[assembly: System.Runtime.Versioning.SupportedOSPlatform("linux")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Ftlc.Tests")]

#if PLUGINS
Ftlc.Plugins.Plugin.Use(new Ftlc.Data.Csv(), new Ftlc.Data.Json(), new Ftlc.Data.Re(), new Ftlc.Data.Sql(), new Ftlc.Data.Toml());
#endif
using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
return await Ftlc.Cli.Main.RunAsync(args, cancel.Token);
