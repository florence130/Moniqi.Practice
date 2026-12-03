using System;
using System.Reflection;

namespace AnoMech.Cn;

internal static class CnTerritorySync
{
    internal static Action<uint> Bind(object scopedService)
    {
        ArgumentNullException.ThrowIfNull(scopedService);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var visible = scopedService.GetType().GetProperty("TerritoryType", flags);
        if (visible?.PropertyType != typeof(uint) || visible.GetMethod == null)
            throw new InvalidOperationException("The client territory reader is unavailable.");
        var service = scopedService;
        var property = visible;
        if (property.SetMethod == null)
        {
            service = scopedService.GetType().GetField("clientStateService", flags)?.GetValue(scopedService)
                ?? throw new InvalidOperationException("The scoped client state has no underlying service.");
            property = service.GetType().GetProperty("TerritoryType", flags);
        }
        if (property?.PropertyType != typeof(uint) || property.SetMethod == null)
            throw new InvalidOperationException("The underlying client territory setter is unavailable.");
        return territory =>
        {
            property.SetValue(service, territory);
            if (visible.GetValue(scopedService) is not uint actual || actual != territory)
                throw new InvalidOperationException("The scoped client territory did not reflect the update.");
        };
    }
}
