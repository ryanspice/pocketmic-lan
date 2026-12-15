using System.Text.Json;

namespace PocketMicReceiver;

public enum CaptureDeviceRole
{
    Console,
    Multimedia,
    Communications,
}

public sealed record CaptureRoleDefaults(string? Console, string? Multimedia, string? Communications)
{
    public string? For(CaptureDeviceRole role) => role switch
    {
        CaptureDeviceRole.Console => Console,
        CaptureDeviceRole.Multimedia => Multimedia,
        CaptureDeviceRole.Communications => Communications,
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };

}

public sealed record CaptureDefaultRoute(CaptureRoleDefaults PreviousDefaults, string TargetDeviceId)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Recovered { get; init; }
}

public sealed record CaptureEndpointInfo(string Id, string FriendlyName);

public sealed record CaptureEndpointResolution(string ExpectedName, IReadOnlyList<CaptureEndpointInfo> Matches)
{
    public bool IsUnique => Matches.Count == 1;
    public CaptureEndpointInfo? Endpoint => IsUnique ? Matches[0] : null;
}

/// <summary>Boundary around Windows' per-role default capture device API.</summary>
public interface IDefaultCaptureEndpointAccess
{
    string? GetDefaultEndpointId(CaptureDeviceRole role);
    bool TrySetDefaultEndpointId(string deviceId, CaptureDeviceRole role, out string error);
}

/// <summary>
/// Owns a reversible default-capture routing change. Writes are applied role by role and rolled
/// back on partial failure. Exit restoration only touches roles that still point at our target.
/// </summary>
public sealed class CaptureDefaultRouting
{
    private static readonly CaptureDeviceRole[] Roles =
    {
        CaptureDeviceRole.Console,
        CaptureDeviceRole.Multimedia,
        CaptureDeviceRole.Communications,
    };

    private readonly IDefaultCaptureEndpointAccess _access;

    private readonly string? _journal;

    public CaptureDefaultRouting(IDefaultCaptureEndpointAccess access, string? journal = null)
    {
        _journal = journal;
        _access = access ?? throw new ArgumentNullException(nameof(access));
    }

    // A previous process cannot prove continuing ownership. Offer manual recovery only.
    public CaptureDefaultRoute? Recover()
    {
        if (_journal == null || !File.Exists(_journal)) return null;
        try
        {
            var saved = JsonSerializer.Deserialize<CaptureDefaultRoute>(File.ReadAllText(_journal));
            if (saved?.PreviousDefaults == null || string.IsNullOrWhiteSpace(saved.TargetDeviceId) ||
                Roles.Any(r => string.IsNullOrWhiteSpace(saved.PreviousDefaults.For(r))) ||
                !TryReadDefaults(out var current, out _) ||
                !Roles.Any(r => current.For(r) == saved.TargetDeviceId && saved.PreviousDefaults.For(r) != saved.TargetDeviceId))
                return null;
            return saved with { Recovered = true };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private bool SaveRoute(CaptureDefaultRoute? route, out string error)
    {
        error = string.Empty;
        if (_journal == null) return true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_journal)!);
            var temp = _journal + "." + Guid.NewGuid().ToString("N");
            File.WriteAllText(temp, JsonSerializer.Serialize(route));
            File.Move(temp, _journal, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = "Could not save microphone recovery information. Check local storage permissions.";
            return false;
        }
    }

    public bool TryRouteTo(string targetDeviceId, out CaptureDefaultRoute? route, out string error)
    {
        route = null;
        if (string.IsNullOrWhiteSpace(targetDeviceId))
        {
            error = "The selected microphone endpoint is unavailable.";
            return false;
        }

        if (!TryReadDefaults(out var previous, out error)) return false;
        if (Roles.Any(role => string.IsNullOrWhiteSpace(previous.For(role))))
        {
            error = "Windows does not have a microphone assigned for every role, so PocketMic cannot safely save and restore them.";
            return false;
        }

        var desired = Roles.ToDictionary(role => role, _ => targetDeviceId);
        if (Roles.All(role => previous.For(role) == targetDeviceId))
        {
            error = "Windows already uses this microphone. Choose another microphone in Sound settings first.";
            return false;
        }
        var snapshot = new CaptureDefaultRoute(previous, targetDeviceId);
        if (!SaveRoute(snapshot, out error)) return false;
        if (!TryApply(previous, desired, out error))
        {
            if (TryReadDefaults(out var after, out _) && after == previous) SaveRoute(null, out _);
            return false;
        }
        route = snapshot;
        return true;
    }

    /// <summary>
    /// A recovered snapshot requires explicit confirmation and only restores unchanged roles.
    /// For a live route, explicit restore honors the user's button press and restores every role in the snapshot.
    /// Exit restore is conservative and restores only roles still assigned to this route.
    /// </summary>
    public bool TryRestore(CaptureDefaultRoute route, bool onlyIfStillTarget, out string error)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (route.Recovered && onlyIfStillTarget) { error = string.Empty; return true; }
        if (!TryReadDefaults(out var current, out error)) return false;

        var desired = new Dictionary<CaptureDeviceRole, string>();
        foreach (var role in Roles)
        {
            var originalId = route.PreviousDefaults.For(role);
            if (string.IsNullOrWhiteSpace(originalId))
            {
                error = $"The previous {role} microphone was not available to restore.";
                return false;
            }

            if ((!onlyIfStillTarget && !route.Recovered) || string.Equals(current.For(role), route.TargetDeviceId, StringComparison.Ordinal))
                desired[role] = originalId;
        }

        return TryApply(current, desired, out error) && SaveRoute(null, out error);
    }

    private bool TryReadDefaults(out CaptureRoleDefaults defaults, out string error)
    {
        try
        {
            defaults = new CaptureRoleDefaults(
                _access.GetDefaultEndpointId(CaptureDeviceRole.Console),
                _access.GetDefaultEndpointId(CaptureDeviceRole.Multimedia),
                _access.GetDefaultEndpointId(CaptureDeviceRole.Communications));
        }
        catch (Exception exception)
        {
            defaults = new CaptureRoleDefaults(null, null, null);
            error = $"Could not read the current Windows microphone assignments: {exception.Message}";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private bool TryApply(
        CaptureRoleDefaults before,
        IReadOnlyDictionary<CaptureDeviceRole, string> desired,
        out string error)
    {
        var changed = new List<CaptureDeviceRole>();
        foreach (var role in Roles)
        {
            if (!desired.TryGetValue(role, out var targetId) ||
                string.Equals(before.For(role), targetId, StringComparison.Ordinal))
                continue;

            if (_access.TrySetDefaultEndpointId(targetId, role, out var setError))
            {
                changed.Add(role);
                continue;
            }

            var rollbackErrors = new List<string>();
            for (var index = changed.Count - 1; index >= 0; index--)
            {
                var changedRole = changed[index];
                var originalId = before.For(changedRole);
                if (string.IsNullOrWhiteSpace(originalId))
                {
                    rollbackErrors.Add($"{changedRole}: previous endpoint was not available to restore");
                    continue;
                }

                if (!_access.TrySetDefaultEndpointId(originalId, changedRole, out var rollbackError))
                    rollbackErrors.Add($"{changedRole}: {rollbackError}");
            }

            error = $"Windows rejected the {role} microphone change: {setError}";
            if (rollbackErrors.Count > 0)
                error += " Rollback was incomplete (" + string.Join("; ", rollbackErrors) + "). Check Windows Sound settings.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

/// <summary>Strict friendly-name pairing for the cable render/capture endpoints we recognize.</summary>
public static class CaptureEndpointMatcher
{
    private static readonly (string Render, string Capture)[] KnownPairs =
    {
        ("VoiceMeeter Aux Input", "VoiceMeeter Aux Output"),
        ("VoiceMeeter Input", "VoiceMeeter Output"),
        ("CABLE Input", "CABLE Output"),
    };

    // WinMM WAVEOUTCAPS exposes only 31 characters plus the terminator.
    // Recover the full render name only if exactly one active endpoint fits.
    public static string? ResolveWaveOutName(string name, IEnumerable<string> activeRenders)
    {
        if (name.Length != 31) return name;
        var matches = activeRenders.Where(r => r.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public static string? ExpectedCaptureName(string renderFriendlyName)
    {
        foreach (var pair in KnownPairs)
        {
            var index = renderFriendlyName.IndexOf(pair.Render, StringComparison.OrdinalIgnoreCase);
            if (index < 0) continue;

            return renderFriendlyName[..index] + pair.Capture + renderFriendlyName[(index + pair.Render.Length)..];
        }

        return null;
    }

    public static CaptureEndpointResolution Resolve(
        string renderFriendlyName,
        IEnumerable<CaptureEndpointInfo> activeCaptureEndpoints)
    {
        var expected = ExpectedCaptureName(renderFriendlyName);
        if (expected is null) return new CaptureEndpointResolution(string.Empty, Array.Empty<CaptureEndpointInfo>());

        var matches = activeCaptureEndpoints
            .Where(endpoint => string.Equals(endpoint.FriendlyName, expected, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return new CaptureEndpointResolution(expected, matches);
    }
}
