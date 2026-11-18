using DscsaBridge.Cli;

namespace DscsaBridge.Tests;

public class CommandLineTests
{
    private static (int ExitCode, string Output, string Error) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exitCode = CommandLine.Run(args, output, error);
        return (exitCode, output.ToString(), error.ToString());
    }

    private static string[] DeliveryArgs(string command, string set) =>
    [
        command,
        "--invoice", Samples.Path(set, "invoice-810.edi"),
        "--asn", Samples.Path(set, "ship-notice-856.edi"),
        "--epcis", Samples.Path(set, "shipment-epcis.xml"),
    ];

    [Fact]
    public void Reconcile_exits_0_for_a_clean_delivery()
    {
        var (exitCode, output, _) = Run(DeliveryArgs("reconcile", Samples.Clean));

        Assert.Equal(CommandLine.Success, exitCode);
        Assert.Contains("All three documents agree", output);
    }

    [Fact]
    public void Reconcile_exits_2_when_documents_disagree()
    {
        var (exitCode, output, _) = Run(DeliveryArgs("reconcile", Samples.Discrepancies));

        Assert.Equal(CommandLine.ReconciliationErrors, exitCode);
        Assert.Contains("LotMismatch", output);
    }

    [Fact]
    public void Receive_writes_a_database_and_prints_stock_on_hand()
    {
        var database = Path.Combine(Path.GetTempPath(), $"dscsa-bridge-test-{Guid.NewGuid():N}.db");
        try
        {
            var (exitCode, output, _) = Run([.. DeliveryArgs("receive", Samples.Clean), "--db", database]);

            Assert.Equal(CommandLine.Success, exitCode);
            Assert.Contains("9 package(s) available", output);
            Assert.True(File.Exists(database));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(database);
        }
    }

    [Fact]
    public void Ack_prints_a_997()
    {
        var (exitCode, output, _) = Run("ack", Samples.Path(Samples.Clean, "invoice-810.edi"));

        Assert.Equal(CommandLine.Success, exitCode);
        Assert.Contains("ST*997*0001~", output);
    }

    [Fact]
    public void Missing_file_is_a_clear_error()
    {
        var (exitCode, _, error) = Run("parse", "no-such-file.edi");

        Assert.Equal(CommandLine.UsageOrInputError, exitCode);
        Assert.Contains("File not found", error);
    }

    [Fact]
    public void Unknown_command_is_a_usage_error()
    {
        var (exitCode, _, error) = Run("frobnicate");

        Assert.Equal(CommandLine.UsageOrInputError, exitCode);
        Assert.Contains("Unknown command", error);
    }
}
