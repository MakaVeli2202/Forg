namespace Forge.Views;

internal static class DriverFilter
{
    internal static bool Matches(string filter, string category, int errorCode) => filter switch
    {
        "All devices" => true,
        "Needs attention only" => errorCode != 0,
        _ => filter == category
    };
}
