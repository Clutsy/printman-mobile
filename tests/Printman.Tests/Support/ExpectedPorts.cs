namespace Printman.Tests.Support;

/// <summary>
/// Hardcoded expectations so tests do not compare a product constant with itself.
/// Windows shares on the standard IPP port. Other systems use 8631 because 631 belongs to CUPS.
/// </summary>
public static class ExpectedPorts
{
    public static int DefaultIpp => OperatingSystem.IsWindows() ? 631 : 8631;
}
