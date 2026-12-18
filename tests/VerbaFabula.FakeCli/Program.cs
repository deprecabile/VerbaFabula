if (await CatalogCli.TryRunFakeAsync(args)) return;
if (await ModelCheckCli.TryRunFakeAsync(args)) return;
if (await CreatorCli.TryRunAsync(args)) return;
if (await ClaudeCodeCli.TryRunFakeAsync(args)) return;
if (await SwitchingCli.TryRunFakeAsync(args)) return;
if (await ProviderCli.TryRunFakeAsync(args)) return;

Console.Error.WriteLine("Comando della CLI simulata non riconosciuto.");
Environment.ExitCode = 1;
