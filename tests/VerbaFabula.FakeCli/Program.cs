if (CatalogCli.TryRunFake(args)) return;
if (await SwitchingCli.TryRunFakeAsync(args)) return;
if (await ProviderCli.TryRunFakeAsync(args)) return;

Console.Error.WriteLine("Comando della CLI simulata non riconosciuto.");
Environment.ExitCode = 1;
