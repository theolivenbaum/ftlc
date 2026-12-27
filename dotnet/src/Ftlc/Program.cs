using Ftlc.Cli;
using Ftlc.Support;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("linux")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Ftlc.Tests")]

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
return await Ftlc.Cli.Main.RunAsync(args, cancel.Token);
