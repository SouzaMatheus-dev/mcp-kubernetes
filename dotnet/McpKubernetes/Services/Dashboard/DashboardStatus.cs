using System.Text.Json;

namespace McpKubernetes.Services.Dashboard;

internal static class DashboardStatus
{
    public static string PodReady(JsonElement pod)
    {
        var ready = DashboardJson.FirstText(pod, ["podStatus", "ready"], ["ready"], ["status", "ready"]);
        if (LooksLikeReady(ready))
        {
            return ready;
        }

        if (TryCountContainers(pod, out var readyCount, out var total) && total > 0)
        {
            return $"{readyCount}/{total}";
        }

        var phase = PodPhase(pod);
        return phase is "Running" or "Succeeded" ? "1/1" : "0/1";
    }

    public static string PodPhase(JsonElement pod)
    {
        foreach (var path in new[]
        {
            new[] { "podStatus", "status" },
            new[] { "podStatus", "podPhase" },
            new[] { "status", "phase" },
            new[] { "phase" },
            new[] { "podPhase" },
        })
        {
            var value = DashboardJson.Text(pod, path);
            if (value != "-" && !value.StartsWith('{') && !value.StartsWith('['))
            {
                return value;
            }
        }

        if (DashboardJson.TryGet(pod, "status", out var status) && status.ValueKind == JsonValueKind.String)
        {
            return status.GetString() ?? "-";
        }

        if (DashboardJson.TryGet(pod, "podStatus", out var podStatus) && podStatus.ValueKind == JsonValueKind.String)
        {
            return podStatus.GetString() ?? "-";
        }

        return "-";
    }

    public static string PodRestarts(JsonElement pod) =>
        DashboardJson.FirstText(pod, ["restartCount"], ["podStatus", "restartCount"], ["status", "restartCount"]);

    public static string WorkloadReady(JsonElement resource)
    {
        var running = FirstNumber(resource,
            ["pods", "running"],
            ["pods", "current"],
            ["podInfo", "running"],
            ["podInfo", "current"],
            ["status", "readyReplicas"],
            ["readyReplicas"]);
        var desired = FirstNumber(resource,
            ["pods", "desired"],
            ["pods", "wanted"],
            ["podInfo", "desired"],
            ["status", "replicas"],
            ["spec", "replicas"],
            ["replicas"]);
        if (running is null && desired is null)
        {
            return "-/-";
        }

        return $"{running ?? 0}/{desired ?? 0}";
    }

    public static string WorkloadUnavailable(JsonElement resource)
    {
        var unavailable = FirstNumber(resource,
            ["status", "unavailableReplicas"],
            ["unavailableReplicas"],
            ["pods", "unavailable"]);
        if (unavailable is not null)
        {
            return unavailable.Value.ToString();
        }

        var failed = FirstNumber(resource, ["pods", "failed"], ["podInfo", "failed"]) ?? 0;
        var pending = FirstNumber(resource, ["pods", "pending"], ["podInfo", "pending"]) ?? 0;
        if (failed + pending > 0)
        {
            return (failed + pending).ToString();
        }

        var running = FirstNumber(resource, ["pods", "running"], ["podInfo", "running"], ["status", "readyReplicas"]);
        var desired = FirstNumber(resource, ["pods", "desired"], ["pods", "wanted"], ["podInfo", "desired"], ["status", "replicas"], ["spec", "replicas"]);
        if (running is not null && desired is not null)
        {
            return Math.Max(0, desired.Value - running.Value).ToString();
        }

        return "0";
    }

    public static string FormatCpu(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "-")
        {
            return "-";
        }

        if (raw.EndsWith("n", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(raw[..^1], out var nano))
        {
            return nano >= 1_000_000 ? $"{nano / 1_000_000d:0.###}m" : $"{nano}n";
        }

        if (raw.All(char.IsDigit))
        {
            return raw + "m";
        }

        return raw;
    }

    public static string FormatMemory(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "-")
        {
            return "-";
        }

        if (long.TryParse(raw, out var bytes))
        {
            if (bytes >= 1024 * 1024)
            {
                return $"{bytes / (1024d * 1024d):0.#}Mi";
            }

            if (bytes >= 1024)
            {
                return $"{bytes / 1024d:0.#}Ki";
            }
        }

        return raw;
    }

    private static bool LooksLikeReady(string value) =>
        value != "-" && value.Contains('/', StringComparison.Ordinal);

    private static bool TryCountContainers(JsonElement pod, out int ready, out int total)
    {
        ready = 0;
        total = 0;
        foreach (var path in new[]
        {
            new[] { "containerStatuses" },
            new[] { "podStatus", "containerStatuses" },
            new[] { "status", "containerStatuses" },
            new[] { "containers" },
        })
        {
            var current = pod;
            var ok = true;
            foreach (var segment in path)
            {
                if (!DashboardJson.TryGet(current, segment, out current))
                {
                    ok = false;
                    break;
                }
            }

            if (!ok || current.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var item in current.EnumerateArray())
            {
                total++;
                if (IsReady(item))
                {
                    ready++;
                }
            }

            if (total > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsReady(JsonElement item)
    {
        if (DashboardJson.TryGet(item, "ready", out var ready))
        {
            return ready.ValueKind == JsonValueKind.True ||
                   (ready.ValueKind == JsonValueKind.String &&
                    bool.TryParse(ready.GetString(), out var parsed) && parsed);
        }

        var state = DashboardJson.FirstText(item, ["state"], ["status"]);
        return state is "Running" or "running" or "ready";
    }

    private static int? FirstNumber(JsonElement element, params string[][] paths)
    {
        foreach (var path in paths)
        {
            var text = DashboardJson.Text(element, path);
            if (text != "-" && int.TryParse(text, out var number))
            {
                return number;
            }
        }

        return null;
    }
}
