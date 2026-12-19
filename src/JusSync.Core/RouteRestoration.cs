namespace JusSync.Core;

public static class RouteRestoration
{
    public static bool ShouldRestore(string leased, string? previous, string? current) =>
        Same(leased, current) && !Same(leased, previous);

    public static string? Target(string leased, string? previous, Endpoint[] inventory)
    {
        if (previous != null && !Same(leased, previous)
            && inventory.Any(endpoint => endpoint.Active && Same(endpoint.Id, previous)))
            return previous;

        var physical = inventory.Where(endpoint => OutputSelection.IsAvailableOutput(endpoint)
            && !Same(endpoint.Id, leased)).ToArray();
        return physical.FirstOrDefault(endpoint => endpoint.Kind == EndpointKind.Speakers)?.Id
            ?? physical.FirstOrDefault()?.Id;
    }

    private static bool Same(string? left, string? right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);
}
