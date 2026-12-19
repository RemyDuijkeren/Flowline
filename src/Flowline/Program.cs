using Flowline.Core.Dataverse;
using Flowline.Core.Solutions;
using Flowline.Core.Updates;
using Flowline.Presentation;
using Flowline;
using Flowline.Core.Validation;
using Flowline.Core.Environments;
using Flowline.Commands;
using Flowline.Settings;
using Flowline.Core.Config;
using Flowline.Core;
using Flowline.Core.Console;
using Flowline.Core.Deploy;
using Flowline.Core.Diagnostics;
using Flowline.Core.FormEvents;
using Flowline.Core.OrphanCleanup;
using Flowline.Core.Plugins;
using Flowline.Core.WebResources;
using Flowline.Generators;
using Flowline.Infrastructure;
using Flowline.Logging;
using Flowline.Services;
using Flowline.Utils;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using Spectre.Console;
using Spectre.Console.Cli;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Azure.Monitor.OpenTelemetry.Exporter;
using Flowline.Diagnostics;
using OpenTelemetry.Logs;
using ILogger = Serilog.ILogger;
using Spectre.Console.Cli.Help;

Console.OutputEncoding = Encoding.UTF8;

Activity.DefaultIdFormat = ActivityIdFormat.W3C;
Activity.ForceDefaultIdFormat = true;

using var activityListener = new ActivityListener
{
    ShouldListenTo = s => s.Name == "Flowline.CLI",
    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
    SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
};
ActivitySource.AddActivityListener(activityListener);

// Create a cancellation token source to handle Ctrl+C
var cancellationTokenSource = new CancellationTokenSource();


var runtimeOptions = new FlowlineRuntimeOptions();
var runTime = DateTimeOffset.UtcNow;

// Register services
var services = new ServiceCollection();
services.AddSingleton<IAnsiConsole>(AnsiConsole.Console);
services.AddSingleton(runtimeOptions);
services.AddSingleton<DataverseConnector>();
// KTD3: the pac-backed bindings the engine declares but never names are supplied here.
services.AddSingleton(sp => new ProfileResolutionService(
    sp.GetRequiredService<IAnsiConsole>(),
    sp.GetRequiredService<DataverseConnector>(),
    sp.GetRequiredService<FlowlineRuntimeOptions>(),
    PacUtils.SelectAuthProfileAsync));
services.AddSingleton<HttpClient>();
services.AddSingleton<NuGetVersionClient>();
services.AddSingleton<XrmContextToolProvider>();
services.AddSingleton<XrmContextRunner>();
services.AddSingleton<SecretResolver>();
services.AddSingleton<IGenerator, PacGenerator>();
services.AddSingleton<IGenerator, XrmContext3Generator>();
services.AddSingleton<IGenerator, XrmContextGenerator>();
services.AddSingleton<IGenerator, EbgGenerator>();
services.AddSingleton<PluginService>();
services.AddSingleton<WebResourceService>();
services.AddSingleton<FormEventService>();
// Single registration site (R13) — DeployCommandPostDeployTests resolves the real provider from this
// same method, so the ordering guarantee can't drift from a hand-written test mirror.
PostDeployServiceRegistration.RegisterPostDeployServices(services);
services.AddSingleton<SubprocessCapture>();
services.AddSingleton<ProjectScaffolder>();
services.AddSingleton<SolutionCreateService>();
services.AddSingleton(sp => new FlowlineValidator(
    new ValidationCacheStore(), PacValidationProbes.Create(sp.GetRequiredService<SubprocessCapture>())));
services.AddSingleton(sp => new CreateEnvironmentResolver(
    sp.GetRequiredService<IAnsiConsole>(),
    sp.GetRequiredService<ProfileResolutionService>(),
    sp.GetRequiredService<FlowlineValidator>(),
    ct => PacUtils.GetEnvironmentsAsync(sp.GetRequiredService<SubprocessCapture>(), ct)));
services.AddSingleton<EnvironmentTargetResolver>();

Serilog.ILogger? serilogLogger = null;
try
{
    var logPath = FlowlineStoragePaths.GetLogsPath(runTime, args.FirstOrDefault());
    try { Directory.CreateDirectory(Path.GetDirectoryName(logPath)!); } catch { } // Intentional: log dir creation failure must not block launch.
    runtimeOptions.TelemetrySalt = new TelemetrySaltStore().LoadOrCreate();
    FlowlineScrubber.Initialize(runtimeOptions.TelemetrySalt);
    serilogLogger = new LoggerConfiguration()
        .MinimumLevel.Debug()
        .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
        .MinimumLevel.Override("System", LogEventLevel.Warning)
        .Enrich.With(new ActivityTraceEnricher())
        .Enrich.With(new ScrubEnricher(FlowlineScrubber.Current))
        .WriteTo.File(logPath, rollingInterval: RollingInterval.Infinite)
        .CreateLogger();
    Log.Logger = serilogLogger;
}
catch { } // Intentional: Serilog init failure must not block command launch.
// Consent is resolved once, here, because both pipelines need the answer and reading it twice means
// reading pac's settings file twice.
var telemetryEnabled = TelemetryConsent.IsEnabled();

// One factory for the whole process, so the exported log records have a single owner to flush. The
// minimum level is Debug to match what the local file holds; Serilog applies its own minimum on top,
// so the file is unchanged.
var loggerFactory = LoggerFactory.Create(b =>
{
    b.ClearProviders().SetMinimumLevel(LogLevel.Debug).AddSerilog(serilogLogger);

    if (!telemetryEnabled || !FlowlineScrubber.Current.HasSalt) return;

    try
    {
        b.AddOpenTelemetry(o => FlowlineTelemetry.ConfigureLogs(o, FlowlineScrubber.Current,
            options => options.AddAzureMonitorLogExporter(
                e => FlowlineTelemetry.ApplyExporterOptions(e, TelemetryConnectionString.Value))));
    }
    catch { } // Intentional: a log exporter that will not build leaves local logging as it was.
});
FlowlineTelemetry.AttachLogPipeline(loggerFactory);

// The exception handler logs through this rather than through Serilog directly, so the one line that
// explains a failure reaches both sinks. Writing to Serilog alone kept it out of the exported log
// entirely, because that pipeline only ever sees ILogger calls.
var programLogger = loggerFactory.CreateLogger("Flowline");

services.AddSingleton<ILoggerFactory>(loggerFactory);
services.AddLogging();
services.AddSingleton<CommandServices>();

runtimeOptions.ArgsRedacted = SubprocessCapture.RedactSensitiveArgs(string.Join(" ", args));

// Configure and run the app
const string applicationName = "flowline";
var app = new CommandApp(new TypeRegistrar(services));
var logLinkShown = false;

app.Configure(config =>
{
    config.SetApplicationName(applicationName);
    config.SetApplicationVersion(FlowlineVersion.Display);
    // Must come after the name/version calls — HelpProvider snapshots settings in its constructor.
    FlowlineHelpProvider.UseFlowlineHeaderColor(config.Settings.HelpProviderStyles!);
    config.SetHelpProvider(new FlowlineHelpProvider(config.Settings));
#if DEBUG
    config.PropagateExceptions();
    config.ValidateExamples();
#endif
    config.SetExceptionHandler((ex, _) =>
    {
        var logFilePath = FlowlineStoragePaths.GetLogsPath(runTime, args.FirstOrDefault());
        var logLink = $"[dim][link={new Uri(logFilePath).AbsoluteUri}]Log: {Markup.Escape(logFilePath)}[/][/]";
        logLinkShown = true;

        // KTD3/KTD4: rendered and scrubbed once here, and the same string is what both sinks get. The
        // exception object is deliberately not handed to Serilog any more — the file sink would render
        // it through {Exception} unscrubbed, and there is no interception point that would catch that
        // without a second implementation of the rules. ToString() covers the inner chain in one pass.
        var scrubbedException = FlowlineScrubber.Current.Scrub(ex.ToString());
        var exceptionType = ex.GetType().FullName ?? ex.GetType().Name;
        var scrubbedMessage = FlowlineScrubber.Current.Scrub(ex.Message);

        switch (ex)
        {
            case FlowlineException fe:
                programLogger.LogError("Command failed: {ExceptionDetail}", scrubbedException);
                FlowlineTelemetry.RecordFailure((int)fe.ExitCode, exceptionType, scrubbedMessage, scrubbedException);
                AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(fe.Message)}");
                WriteExceptionContext(fe, serilogLogger);
                AnsiConsole.MarkupLine(logLink);
                return (int)fe.ExitCode;
            // Above the timeout arm on purpose: this derives from OperationCanceledException, and
            // DataverseTimeout.Matches reads one of those raised without the Ctrl+C token as a timed-out
            // request. Esc would otherwise be reported as an unreachable environment.
            case PromptCancelledException:
                programLogger.LogInformation("Cancelled at a prompt");
                FlowlineTelemetry.RecordExit((int)ExitCode.Cancelled);
                AnsiConsole.MarkupLine("[yellow]Cancelled.[/]");
                return (int)ExitCode.Cancelled;
            // A Dataverse request timeout is an environment condition, not a Flowline bug, so it
            // gets the same clean treatment as a FlowlineException. It has to sit above the
            // OperationCanceledException arm: the HttpClient path throws TaskCanceledException,
            // which would otherwise be reported as a user Ctrl+C and exit 130.
            case var _ when DataverseTimeout.Matches(ex, cancellationTokenSource.IsCancellationRequested):
                programLogger.LogError("Dataverse request timed out: {ExceptionDetail}", scrubbedException);
                FlowlineTelemetry.RecordFailure((int)ExitCode.Timeout, exceptionType, scrubbedMessage, scrubbedException);
                AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(DataverseTimeout.Message)}");
                AnsiConsole.MarkupLine($"[dim]{Markup.Escape(DataverseTimeout.NextStep(args.FirstOrDefault()))}[/]");
                AnsiConsole.MarkupLine(logLink);
                return (int)ExitCode.Timeout;
            case OperationCanceledException:
                programLogger.LogInformation("Command cancelled by user");
                FlowlineTelemetry.RecordExit((int)ExitCode.Cancelled);
                return (int)ExitCode.Cancelled;
            // Covers CommandParseException (e.g. "--force" with no value swallowed the next
            // token) and other CommandRuntimeException shapes (e.g. a required positional like
            // deploy's <target> going missing because --force consumed it instead) — both are
            // malformed CLI invocations, not application bugs, so they get the same clean
            // treatment as a FlowlineException rather than a raw internal stack trace.
            case CommandRuntimeException cre:
                programLogger.LogError("Command failed: {ExceptionDetail}", scrubbedException);
                FlowlineTelemetry.RecordFailure((int)ExitCode.ValidationFailed, exceptionType, scrubbedMessage, scrubbedException);
                // "Unknown command 'dev'" is true and teaches nothing when the token is a perfectly good
                // environment in the wrong position. Only this one shape is recognised, and it cannot
                // match an invocation the parser would have accepted.
                var hint = SettingsSupport.BuildArgumentOrderHint(args)
                           ?? SettingsSupport.BuildTypeValueHint(args)
                           ?? SolutionNameSettings.BuildPositionalHint(args)
                           ?? CliConfiguration.BuildMissingValueHint(cre.Message);
                // Spectre's own rendering points a caret at the bad token and, for a mistyped command,
                // adds "Did you mean ...?". It carries its own "Error:" label, so it replaces ours.
                if (hint is null && cre.Pretty is not null)
                    AnsiConsole.Write(cre.Pretty);
                else
                    AnsiConsole.MarkupLine("[red]Error:[/] " + Markup.Escape(hint ?? cre.Message));
                if (CliConfiguration.BuildHelpPointer(args, cre.Message) is { } pointer)
                    AnsiConsole.MarkupLine($"[dim]{Markup.Escape(pointer)}[/]");
                WriteExceptionContext(cre, serilogLogger);
                AnsiConsole.MarkupLine(logLink);
                return (int)ExitCode.ValidationFailed;
            default:
                programLogger.LogError("Unhandled exception: {ExceptionDetail}", scrubbedException);
                FlowlineTelemetry.RecordFailure((int)ExitCode.GeneralError, exceptionType, scrubbedMessage, scrubbedException);
                AnsiConsole.WriteException(ex, ExceptionFormats.ShortenPaths);
                WriteExceptionContext(ex, serilogLogger);
                AnsiConsole.MarkupLine(logLink);
                return 1;
        }
    });

    CliConfiguration.Configure(config);
});

AnsiConsole.Console.Pipeline.Attach(new VerboseFilterHook(runtimeOptions));
AnsiConsole.Console.Pipeline.Attach(new LoggingRenderHook(
    loggerFactory.CreateLogger<LoggingRenderHook>()
));

// Tab-level state for a long run: the terminal's own progress indicator while the command works, and
// an outcome marker in the title once it stops. Wrapping RunAsync is the only point that sees every
// path that unwinds — SetExceptionHandler runs *inside* CommandApp, so a handled FlowlineException is
// already an exit code by the time it gets here, and a Spectre interceptor would never observe it.
// Ctrl+C needs nothing extra: the token cancels, RunAsync returns ExitCode.Cancelled, and the wrapper
// reports it after the CancelKeyPress handler below has had its say.
var tabStatus = TerminalTabStatus.Start(AnsiConsole.Console, TerminalTabStatus.LabelFor(args, applicationName));

// First Ctrl+C cancels the token and lets the run unwind. Code that ignores the token (a pac call, a
// Dataverse request) would otherwise swallow every later press, so the second one exits right away.
// Environment.Exit fires ProcessExit, which finishes the tab indicator (idempotent, so Cancelled from
// here wins) and flushes telemetry within its bound. Registered after tabStatus exists for that reason.
var cancelPresses = 0;
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    if (Interlocked.Increment(ref cancelPresses) == 1)
    {
        cancellationTokenSource.Cancel();
        Console.Error.WriteLine("Cancelling. Press Ctrl+C again to force quit.");
        return;
    }

    tabStatus.Finish((int)ExitCode.Cancelled);
    Environment.Exit((int)ExitCode.Cancelled);
};

// The run's root span, and the exporter behind it when consent allows one. Above RunAsync because the
// exception handler runs *inside* CommandApp, and the span it tags has to still be current there — the
// command's own span is already disposed by the time the exception reaches the handler.
// KTD6/R6: the solution name and the project folder name are registered here, not only in the
// command pipeline, because not every command runs that pipeline — StatusCommand derives from
// AsyncCommand directly, and it renders the solution unique name, which LoggingRenderHook tees into
// the log file. Both lookups are file reads. The branch name is not registered here on purpose: it
// costs a git subprocess, and the commands that write one all go through FlowlineCommand, which
// registers it from a probe it has already paid for.
try
{
    var scrubRoot = FlowlineCommand<DriftCommand.Settings>.FindFlowlineProjectRoot(Directory.GetCurrentDirectory());
    if (scrubRoot is not null)
    {
        FlowlineScrubber.Current.AddKnownValue(ProjectConfig.Load(scrubRoot)?.Solution?.UniqueName);
        FlowlineScrubber.Current.AddKnownPath(scrubRoot);
    }
}
catch { } // Intentional: nothing about scrubbing setup is worth failing a launch for.

// Fires only when a provider was actually built, so an opted-out run, or a build with no connection
// string, writes nothing (R2, R10).
// Scrubbed, because the first argument is not always a command name: it is whatever was typed, and
// the CommandRuntimeException arm above exists precisely because an environment URL lands there when
// it is passed in the wrong position. The span's name is exported as-is, so it goes through the same
// rules as every tag value.
var runName = FlowlineScrubber.Current.Scrub(args.FirstOrDefault()) ?? applicationName;

var telemetrySending = FlowlineTelemetry.Start(
    runName, FlowlineScrubber.Current, TelemetryConnectionString.Value, telemetryEnabled);

// Environment.Exit (five call sites in GitUtils/PacUtils/DotNetUtils) terminates without unwinding, so
// the wrapper's finally never runs and the indicator would be left spinning for the rest of the
// session. Finish is idempotent, so this is a no-op after a normal exit. Telemetry rides the same
// hook for the same reason, and its flush is idempotent too.
AppDomain.CurrentDomain.ProcessExit += (_, _) =>
{
    tabStatus.Finish((int)ExitCode.GeneralError);
    FlowlineTelemetry.Flush();
};

// ProcessExit does not fire for a bare console app on SIGTERM — a timeout wrapper or a job
// cancellation would otherwise leave the indicator running. Ctrl+C is not handled here; it already
// unwinds through CancelKeyPress and the wrapper below.
using var sigTerm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ =>
{
    tabStatus.Finish((int)ExitCode.Cancelled);
    FlowlineTelemetry.Flush();
});

var exitCode = await tabStatus.RunAsync(async () =>
{
    var code = await app.RunAsync(args, cancellationTokenSource.Token);

    // Commands that return a non-zero exit code directly (e.g. build/pack failures) instead of throwing
    // a FlowlineException skip SetExceptionHandler entirely, so its "Log: ..." pointer never printed.
    if (code != 0 && !logLinkShown)
    {
        var logFilePath = FlowlineStoragePaths.GetLogsPath(runTime, args.FirstOrDefault());
        AnsiConsole.MarkupLine($"[dim][link={new Uri(logFilePath).AbsoluteUri}]Log: {Markup.Escape(logFilePath)}[/][/]");
    }

    return code;
});

FlowlineTelemetry.RecordExit(exitCode);
FlowlineTelemetry.RecordInvocation(runtimeOptions.ArgsRedacted);

// Late on purpose, not at startup: by now the scrubber has been told the solution and branch names,
// so this line hashes the same way the exported copy does. Written at all only when the command
// pipeline did not already log it — it never runs for --help, --version or a parse failure, which are
// the invocations that otherwise leave nothing behind but a render-hook line.
if (runtimeOptions.CommandName is null)
    programLogger.LogInformation("Command: {Args}", runtimeOptions.ArgsRedacted);

// After the command has had its say, so the notice reads as a footnote rather than as a banner above
// the logo, and still before the flush below, which is what actually sends. Only on a run that built
// a provider, so an opted-out run, or a build with no connection string, writes nothing (R2, R10).
if (telemetrySending)
    TelemetryDisclosure.ShowOnce();

FlowlineTelemetry.Flush();
Log.CloseAndFlush();
return exitCode;

void WriteExceptionContext(Exception ex, ILogger? logger)
{
    foreach (var key in ex.Data.Keys)
    {
        AnsiConsole.MarkupLine($"[dim]{key}: {ex.Data[key]}[/]");
        logger?.Debug("Context: {Key} = {Value}", key, ex.Data[key]);
    }

    if (ex.HelpLink is not null)
        AnsiConsole.MarkupLine($"[dim][link={ex.HelpLink}]See: {Markup.Escape(ex.HelpLink)}[/][/]");
}

namespace Flowline
{
    // R13: single registration site for the pre-import service ordering guarantee — the missing-component
    // gate must stay first (a seconds-long read-only check), ahead of the solution checker and the
    // environment backup, so a doomed deploy stops before that slower work is spent. Do not reorder these
    // three without reading R13 in docs/plans/2026-08-09-001-feat-deploy-import-preflight-plan.md.
    // DeployCommandPostDeployTests resolves a real ServiceProvider from this method, so the ordering
    // guarantee can't drift from a hand-written test mirror.
    internal static class PostDeployServiceRegistration
    {
        public static void RegisterPostDeployServices(IServiceCollection services)
        {
            services.AddSingleton<IPostDeployService, MissingComponentCheckService>();
            services.AddSingleton<IPostDeployService, SolutionCheckService>();
            services.AddSingleton<IPostDeployService, BackupService>();
            OrphanHandlerRegistration.RegisterOrphanHandlers(services);
            // U4/KTD1: factory, not a constant instance — resolved at container-build time, ahead of
            // RootFolder being set on any command instance, so it walks the CWD itself (same lookup
            // FlowlineCommand<TSettings>.ExecuteAsync does for RootFolder) rather than reading a value
            // that doesn't exist yet. No project root found (e.g. a bare CWD) still registers a lookup —
            // anchored there — rather than leaving orphan cleanup unable to run without a repository.
            services.AddSingleton<IComponentProvenanceLookup>(_ =>
                new GitComponentProvenanceLookup(
                    FlowlineCommand<DriftCommand.Settings>.FindFlowlineProjectRoot(Directory.GetCurrentDirectory())
                        ?? Directory.GetCurrentDirectory()));
            services.AddSingleton<OrphanCleanupService>();
            services.AddSingleton<IPostDeployService>(sp => sp.GetRequiredService<OrphanCleanupService>());
            // After orphan cleanup, which can deactivate a workflow: the file's state has to win. Before the
            // two package assembly services, which stay last. No skip flag, so ResolveActiveServices keeps it;
            // it does nothing unless deploy was given --settings-file.
            services.AddSingleton<IPostDeployService, SettingsApplyService>();
            // Pre-import only, and deliberately after the backup above: it is the first service that
            // writes to the target, so a restore point exists before it does. After orphan cleanup too,
            // so cleanup classifies the target it has always seen rather than one holding a record
            // created seconds earlier. Has no skip flag, like the check below.
            services.AddSingleton<IPostDeployService, PluginPackageAssemblyRepairService>();
            // KTD3: last, so it observes the state the deploy actually leaves behind — orphan cleanup
            // above can delete a pluginassembly or redirect to a pluginpackage delete, and a verdict
            // read before that would describe a target that no longer exists. Has no skip flag (R8),
            // so ResolveActiveServices never filters it out.
            services.AddSingleton<IPostDeployService, PluginPackageAssemblyCheckService>();
        }
    }

    // U11/R10/R21/R23/R24: command registration, root examples and strict parsing all live here —
    // ProgramParsingTests builds a CommandApp through this same method, so a test proving the parser's
    // behavior (strict parsing, root examples) proves the real production
    // configuration rather than a hand-written mirror that can drift from it.
    internal static class CliConfiguration
    {
        // Spectre's missing-argument error names the leaf command only ("Command 'set'") and shows no
        // usage. The command words are the leading tokens up to the first option; a required argument
        // is missing, so no positional value can sit among them. Matches Spectre's message text, which
        // a test pins so an upgrade that rewords it fails CI instead of dropping the pointer.
        // A valued option with nothing after it ("pull --bump") makes Spectre try to convert its internal
        // '__default_command' token and report that, which names neither the option nor the fix. The
        // message carries the valid values but not the option, and guessing the option from args goes
        // wrong when a switch follows it ("--bump --verbose"), so the hint lists the values instead.
        const string MissingValueMarker = "Failed to convert '__default_command'";

        public static string? BuildMissingValueHint(string message)
        {
            if (!message.StartsWith(MissingValueMarker, StringComparison.Ordinal))
                return null;

            var valuesAt = message.IndexOf("Valid values are ", StringComparison.Ordinal);
            if (valuesAt < 0)
                return "An option is missing its value.";

            var values = message[(valuesAt + "Valid values are ".Length)..]
                .Split(',', StringSplitOptions.TrimEntries)
                .Select(v => v.Trim('\'').ToLowerInvariant())
                .Where(v => v.Length > 0);
            return $"An option is missing its value. It takes one of: {string.Join(", ", values)}.";
        }

        public static string? BuildHelpPointer(IReadOnlyList<string> args, string message)
        {
            if (!message.Contains("is missing required argument", StringComparison.Ordinal)
                && !message.StartsWith(MissingValueMarker, StringComparison.Ordinal))
                return null;

            var commandWords = args.TakeWhile(a => !a.StartsWith('-')).ToArray();
            return commandWords.Length == 0
                ? null
                : $"Run 'flowline {string.Join(' ', commandWords)} --help' for usage and examples.";
        }

        public static void Configure(IConfigurator config)
        {
            // R10: an old or removed option spelling (e.g. --pluginFile) now fails with the parser's own
            // "Unknown option" error instead of being silently ignored.
            config.Settings.StrictParsing = true;

            // R23: the only root-level examples — clone, push, pull, deploy cover a first run end to
            // end. With none registered, Spectre falls back to filling root help from every child
            // command's own examples instead.
            config.AddExample("clone", "ContosoSales");
            config.AddExample("push");
            config.AddExample("pull");
            config.AddExample("pack");
            config.AddExample("deploy", "prod");

            // init = create a brand-new publisher + empty unmanaged solution in DEV, then scaffold the repo
            config.AddCommand<InitCommand>("init")
                  .WithDescription("Create an empty unmanaged solution, and optionally a publisher, in a DEV environment, then scaffold the repo around it. Run when the Dataverse solution still has to be created. DEV only, via --env dev (default) or a DEV URL.")
                  .WithExample("init", "MySolution")
                  .WithExample("init", "MySolution", "--env", "https://contoso-dev.crm4.dynamics.com", "--publisher-prefix", "contoso");

            // clone = Clone solution from environment to local folder
            config.AddCommand<CloneCommand>("clone") // init (new repo) or clone (existing repo)
                  .WithDescription("Set up a Flowline project from an existing Dataverse solution: folder structure, unpacked XML, Plugins and WebResources projects, AGENTS.md. Reads from --env <role|url>, usually PROD, or the configured environment. Run once per solution; safe to re-run, it recreates what is missing.")
                  .WithExample("clone", "ContosoCustomizations", "--env", "https://contoso.crm4.dynamics.com")
                  .WithExample("clone", "ContosoCustomizations", "--env", "https://contoso-test.crm4.dynamics.com", "--managed");

            // push = build and register assets straight into DEV. A branch with a default command: bare push
            // pushes every target the project has, and each subcommand pushes one target with only the
            // options that apply to it. Shared options are declared on PushSettings, the branch's settings
            // type, so `push -h` lists them and they bind on either side of the subcommand name.
            config.AddBranch<PushSettings>("push", push =>
            {
                push.SetDescription("Build the plugin assembly and web resources and register them straight into DEV, plugin steps included. Run after plugin or web resource changes. Bare push pushes every target the project has; name one to push only that. DEV only, via --env dev (default) or a DEV URL.");
                push.SetDefaultCommand<PushCommand>();

                push.AddExample("push");
                push.AddExample("push", "--dry-run");
                push.AddExample("push", PushPluginsCommand.Name, "--assembly-only");
                push.AddExample("push", PushWebResourcesCommand.Alias, "--path", "./dist", "--solution-name", "ContosoCustomizations");

                push.AddCommand<PushPluginsCommand>(PushPluginsCommand.Name)
                    .WithDescription("Build the plugin assemblies and register them in DEV, steps and Custom APIs included. Outside a Flowline project, push a pre-built .dll or .nupkg with --path. Use 'flowline push -h' for the options every push command takes.")
                    .WithExample("push", PushPluginsCommand.Name)
                    .WithExample("push", PushPluginsCommand.Name, "--assembly-only")
                    .WithExample("push", PushPluginsCommand.Name, "--path", "./bin/Release/Plugins.dll", "--solution-name", "ContosoCustomizations");

                push.AddCommand<PushWebResourcesCommand>(PushWebResourcesCommand.Name)
                    .WithAlias(PushWebResourcesCommand.Alias)
                    .WithDescription("Build the web resources and sync them to DEV, form event handlers included. Outside a Flowline project, push a built folder with --path. Use 'flowline push -h' for the options every push command takes. Alias: wr")
                    .WithExample("push", PushWebResourcesCommand.Name)
                    .WithExample("push", PushWebResourcesCommand.Alias, "--no-publish")
                    .WithExample("push", PushWebResourcesCommand.Name, "--path", "./dist", "--solution-name", "ContosoCustomizations");
            });

            // Pull changes to local repo (export solution and unpack). No sync alias: the name is kept free for a later command.
            config.AddCommand<PullCommand>("pull")
                  .WithDescription("Export the solution from DEV, bump the patch version, unpack it to source-controlled XML, and write CHANGES.md and the context docs. Run after testing in DEV, with a clean working tree. DEV only, via --env dev (default) or a DEV URL.")
                  .WithExample("pull")
                  .WithExample("pull", "--managed", "--bump", "minor")
                  .WithExample("pull", "--tidy-connrefs")
                  .WithExample("pull", "--env", "https://contoso-dev.crm4.dynamics.com");

            // Pack (solution zip without a target environment)
            config.AddCommand<PackCommand>("pack")
                  .WithDescription("Pack the committed solution into a versioned zip, without a target environment. Run it in CI or before a hand-off. Runs the solution checker, needs a clean git working tree (--force dirty to check uncommitted work packs), and writes to artifacts/ unless --output says otherwise. Import the zip later with 'deploy <env> --path'.")
                  .WithExample("pack")
                  .WithExample("pack", "--output", "./drop")
                  .WithExample("pack", "--skip-solution-check")
                  .WithExample("pack", "--unmanaged");

            // Deploy (pack and import solution into environment)
            config.AddCommand<DeployCommand>("deploy")
                  .WithDescription("Pack the solution from the repo and import it into the target environment (test, uat, prod, or URL). Needs a clean git working tree, or --path to import a pre-built zip from any folder. Packs fresh on every run; use pack and --path to import one build into several environments.")
                  .WithExample("deploy", "prod")
                  .WithExample("deploy", "https://contoso-test.crm4.dynamics.com/")
                  .WithExample("deploy", "test", "--binaries-from-build")
                  .WithExample("deploy", "test", "--path", "artifacts/ContosoCustomizations_1_2_0_0.zip")
                  .WithExample("deploy", "test", "--settings-file", "deploymentSettings.test.json")
                  .WithExample("deploy", "https://contoso-uat.crm4.dynamics.com/", "--path", "ContosoCustomizations_1_2_0_0.zip");

            // copy/provision = Copy Source environment to destination environment
            config.AddCommand<ProvisionCommand>("provision")
                  .WithDescription("Create a DEV, TEST, or UAT environment by copying production. Saves the environment URL to .flowline. One-time setup per environment.")
                  .WithExample("provision", "dev")
                  .WithExample("provision", "dev", "--env", "https://contoso.crm4.dynamics.com", "--force", "overwrite")
                  .WithExample("provision", "test", "--copy", "full", "--suffix", "mytest");

            // Generate early-bound C# types from solution entities via pac modelbuilder build
            config.AddCommand<GenerateCommand>("generate")
                  .WithDescription("Generate early-bound C# types from solution entities and custom APIs, overwriting Plugins/Models/. Run after adding or changing entities or custom APIs. Targets any environment via --env (default: dev).")
                  .WithExample("generate")
                  .WithExample("generate", "--namespace", "Contoso.Plugins.Models", "--extra-tables", "account,contact")
                  .WithExample("generate", "--generator", "xrmcontext3");

            config.AddCommand<StatusCommand>("status")
                  .WithDescription("Show configured environments, connection status, solution version, PAC CLI auth, and git state. Run to verify setup before other commands.")
                  .WithExample("status");

            // drift = read-only comparison of committed source vs a named live environment (never mutates)
            config.AddCommand<DriftCommand>("drift")
                  .WithDescription("Compare committed source against a live environment (dev, test, uat, prod, or a URL) and list components that live there but are missing from source. Read-only. Run against prod or test to catch drift, or dev as a preview before pull. Git history instead: 'diff'.")
                  .WithExample("drift", "prod")
                  .WithExample("drift", "test")
                  .WithExample("drift", "https://contoso-test.crm4.dynamics.com/")
                  .WithExample("drift", "https://contoso-test.crm4.dynamics.com/", "--path", "ContosoCustomizations_1_2_0_0.zip");

            // diff = read-only comparison of two points in git history; the git counterpart to drift
            config.AddCommand<DiffCommand>("diff")
                  .WithDescription("Report which solution components changed between two points in git history: two optional refs, or a git-style range. Read-only and offline. Run before a commit to see what a DEV session changed, or between two tags for a release. Live environment instead: 'drift'.")
                  .WithExample("diff")
                  .WithExample("diff", "v1.2.0")
                  .WithExample("diff", "v1.2.0", "v1.3.0")
                  .WithExample("diff", "v1.2.0...v1.3.0");

            // settings = the per-environment configuration surface. Sits beside deploy rather than inside it:
            // the values and component states a settings file carries change on their own schedule, and
            // re-running a whole import to flip one flow back on is the wrong unit of work.
            //
            // A branch rather than one leaf with mode flags: five component kinds plus apply and capture do
            // not fit one verb without a flag-contradiction matrix for every pair.
            //
            // Registration order is the grouping (KTD18). Spectre renders commands in the order they are
            // added, not alphabetically, so the two whole-file operations come before the five component
            // kinds and the help reads as two groups with no mechanism.
            //
            // No default command, so a bare `flowline settings` gets Spectre's own help exactly as a bare
            // `flowline sln` does. A hand-written screen was tried and removed: it printed less than the
            // real help — no description, no examples, no options — and carried a second copy of every
            // operation name and description, free to drift from the registrations below.
            config.AddBranch("settings", settings =>
            {
                // The five component operations share a shape and a set of caveats. Stated once here
                // rather than five times below: repeating them cost about 140 words on one screen and
                // made a list of seven read as a wall. It is also the only place the optional [name] can
                // be documented — Spectre's command table renders required arguments and omits optional
                // ones, and its help API exposes no parameter name to render a fuller signature with.
                settings.SetDescription(
                    "Read or change one environment's configuration: environment variable values, " +
                    "connection references, and flow, workflow, plugin step, form and view state. " +
                    "Component operations take the environment, then the component name: leave it out " +
                    "to list or pick one, but a script that changes a component must name it. Narrow " +
                    "with --type. They run any time, " +
                    "against components already present in the target.");

                settings.AddCommand<SettingsApplyCommand>("apply")
                        .WithDescription("Apply a settings file to an environment. Touches only the components the file names, and is safe to re-run.")
                        .WithExample("settings", "apply", "test")
                        .WithExample("settings", "apply", "prod", "--dry-run")
                        .WithExample("settings", "apply", "test", "--settings-file", "settings.test.json");

                settings.AddCommand<SettingsCaptureCommand>("capture")
                        // Omitting the environment stopped meaning "sweep them all" when that form became
                        // a prompt at a terminal and a typed failure in a script. The bare example went
                        // with it: it read as a scriptable form and is not one.
                        .WithDescription("Write a settings file from an environment. Omit the environment at a terminal to pick from the ones the project configures; scripts must name one.")
                        .WithExample("settings", "capture", "test")
                        .WithExample("settings", "capture", "https://contoso-test.crm4.dynamics.com/", "--solution-name", "ContosoCustomizations");

                // Two component operations, named for what they do rather than for what they address
                // (KTD25). The kind is a filter, so the process family can grow — business rules, business
                // process flows, actions and whatever category the platform ships next — without the
                // command list growing with it. One class per flag set, so the parser still rejects
                // --value on a flow and --on on a variable with no hand-written check (KTD4).
                settings.AddCommand<SettingsToggleCommand>("toggle")
                        .WithDescription("Turn a component on or off, or read its state. Covers cloud flows, classic workflows, business rules, business process flows, actions, plugin steps, main forms and public views.")
                        .WithExample("settings", "toggle", "prod", "ApprovalFlow", "--off")
                        .WithExample("settings", "toggle", "test", "--type", "flow")
                        .WithExample("settings", "toggle", "prod", "contoso_AutoNumber", "--on");

                settings.AddCommand<SettingsSetCommand>("set")
                        .WithDescription("Set an environment variable's value or bind a connection reference, or read either. An empty value is refused; 'null' clears a variable's value so its default applies. Every value at once: 'capture'.")
                        .WithExample("settings", "set", "prod", "contoso_ApiUrl", "--value", "https://api.contoso.com")
                        .WithExample("settings", "set", "test", "contoso_ApiUrl", "--value", "null")
                        .WithExample("settings", "set", "test", "--type", "connref")
                        .WithExample("settings", "set", "test", "contoso_ApiUrl");
            });

            // scaffold = write a project template locally; needs no Dataverse connection
            config.AddCommand<ScaffoldCommand>("scaffold")
                  .WithAlias("new")
                  .WithDescription("Write a project template into the current folder, offline. Names the project after the nearest solution file up to the repo root and adds it there; with none found the template lands alone and the run says so. Skips when the project is already there. Alias: new")
                  .WithExample("scaffold", "webresources")
                  .WithExample("new", "webresources")
                  .WithExample("scaffold", "webresources", "--output", "./ContosoSales", "--name", "Scripts");

            // A branch rather than a flat 'sln-add' because 'flowline sln add' reads as a one-word substitution for the 'dotnet sln add'.
            config.AddBranch("sln", sln =>
            {
                sln.SetDescription("Modify a .NET solution file (.sln or .slnx).");

                sln.AddCommand<SlnAddCommand>("add")
                   .WithDescription("Add a .cdsproj to a .sln or .slnx solution file, the way 'dotnet sln add' does for other project types.")
                   .WithExample("sln", "add", "Solution/MySolution.cdsproj");
            });
        }
    }
}
