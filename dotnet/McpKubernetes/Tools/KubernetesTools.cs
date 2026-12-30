using System.ComponentModel;
using ModelContextProtocol.Server;
using McpKubernetes.Services;

namespace McpKubernetes.Tools;

[McpServerToolType]
public sealed class KubernetesTools(McpConfig config, KubernetesReader reader, IClusterOps cluster)
{
    [McpServerTool, Description("Mostra o contexto atual (API nativa/Rancher ou Dashboard), host e modo somente leitura.")]
    public Task<string> ContextoAtual() => reader.SafeAsync(cluster.DescribeContextAsync);

    [McpServerTool, Description("Uma chamada: estado do workload, pods ruins, eventos e logs atuais/previous. Use antes de obter_pod e logs_pod.")]
    public Task<string> DiagnosticarWorkload(string workload, string @namespace = "", int tail = 40) =>
        reader.SafeAsync(async () =>
        {
            var ns = RequireNamespace(@namespace);
            if (ns.StartsWith("Bloqueado:", StringComparison.Ordinal))
            {
                return ns;
            }

            if (string.IsNullOrWhiteSpace(workload))
            {
                return "Bloqueado: informe o workload.";
            }

            if (tail < 1 || tail > config.MaxLogLines)
            {
                return $"Bloqueado: tail deve estar entre 1 e {config.MaxLogLines}.";
            }

            var deployments = await cluster.ListDeploymentsAsync(ns, null).ConfigureAwait(false);
            var pods = await cluster.ListPodsAsync(ns, null, null, workload.Trim(), 20, 1).ConfigureAwait(false);
            var events = await cluster.ListEventsAsync(ns, workload.Trim()).ConfigureAwait(false);
            var podName = FirstPodName(pods);
            string? logs = null;
            string? previous = null;
            if (!string.IsNullOrWhiteSpace(podName))
            {
                logs = await cluster.LogsPodAsync(podName, ns, null, tail, 0, false).ConfigureAwait(false);
                if (pods.Contains("CrashLoop", StringComparison.OrdinalIgnoreCase) ||
                    HasRestarts(pods))
                {
                    previous = await cluster.LogsPodAsync(podName, ns, null, tail, 0, true).ConfigureAwait(false);
                }
            }

            var verdict = ClassifyWorkload(deployments, pods, events);
            return KubernetesReader.JoinLines(
                "tool=diagnosticar_workload",
                "verdict=" + verdict,
                "namespace=" + ns,
                "workload=" + workload.Trim(),
                "pod=" + (podName ?? "(nenhum)"),
                "next=" + (verdict is "FAILED" or "DEGRADED" ? "obter_pod no pod citado" : "evidencia insuficiente para aprofundar"),
                "",
                "=== deployments ===",
                Clip(deployments, 1200),
                "",
                "=== pods ===",
                Clip(pods, 1200),
                "",
                "=== eventos ===",
                Clip(events, 1200),
                "",
                "=== logs ===",
                Clip(logs ?? "(sem pod para ler log)", 1200),
                previous is null ? "" : "=== logs previous ===",
                previous is null ? "" : Clip(previous, 1200));
        });

    [McpServerTool, Description("Diagnostica acesso ao cluster (API nativa ou Dashboard). Use quando as outras tools derem 404.")]
    public Task<string> DiagnosticarAcesso(string @namespace = "") =>
        reader.SafeAsync(() => cluster.DiagnoseAsync(@namespace));

    [McpServerTool, Description("Lista namespaces visíveis para o token/kubeconfig conectado.")]
    public Task<string> ListarNamespaces() =>
        reader.SafeAsync(cluster.ListNamespacesAsync);

    [McpServerTool, Description("Lista pods de um namespace. Prefira informar o namespace. Use prefixo, workload, limite e pagina para recortar listas grandes.")]
    public Task<string> ListarPods(
        string @namespace = "",
        string labelSelector = "",
        string prefixo = "",
        string workload = "",
        int limite = 0,
        int pagina = 1) =>
        reader.SafeAsync(async () =>
        {
            var ns = RequireNamespace(@namespace);
            return ns.StartsWith("Bloqueado:", StringComparison.Ordinal)
                ? ns
                : await cluster.ListPodsAsync(
                    ns,
                    EmptyToNull(labelSelector),
                    EmptyToNull(prefixo),
                    EmptyToNull(workload),
                    limite > 0 ? limite : null,
                    pagina).ConfigureAwait(false);
        });

    [McpServerTool, Description("Obtém um pod (status, probes, restarts, imagem, limites). Não retorna Secret.")]
    public Task<string> ObterPod(string name, string @namespace = "") =>
        reader.SafeAsync(async () =>
        {
            var ns = RequireNamespace(@namespace);
            return ns.StartsWith("Bloqueado:", StringComparison.Ordinal)
                ? ns
                : await cluster.GetPodAsync(name, ns).ConfigureAwait(false);
        });

    [McpServerTool, Description("Lê logs de um pod com recorte (tail/since). Use previous=true se o container reiniciou.")]
    public Task<string> LogsPod(
        string name,
        string @namespace = "",
        string container = "",
        int tail = 100,
        int sinceSeconds = 0,
        bool previous = false) =>
        reader.SafeAsync(async () =>
        {
            var ns = RequireNamespace(@namespace);
            if (ns.StartsWith("Bloqueado:", StringComparison.Ordinal))
            {
                return ns;
            }

            if (tail < 1 || tail > config.MaxLogLines)
            {
                return $"Bloqueado: tail deve estar entre 1 e {config.MaxLogLines}.";
            }

            return await cluster.LogsPodAsync(
                name,
                ns,
                EmptyToNull(container),
                tail,
                sinceSeconds,
                previous).ConfigureAwait(false);
        });

    [McpServerTool, Description("Lista events de um namespace. Opcionalmente filtra pelo nome do objeto envolvido.")]
    public Task<string> ListarEventos(string @namespace = "", string involvedObject = "") =>
        reader.SafeAsync(async () =>
        {
            var ns = RequireNamespace(@namespace);
            return ns.StartsWith("Bloqueado:", StringComparison.Ordinal)
                ? ns
                : await cluster.ListEventsAsync(ns, EmptyToNull(involvedObject)).ConfigureAwait(false);
        });

    [McpServerTool, Description("Lista Deployments de um namespace.")]
    public Task<string> ListarDeployments(string @namespace = "", string labelSelector = "") =>
        reader.SafeAsync(async () =>
        {
            var ns = RequireNamespace(@namespace);
            return ns.StartsWith("Bloqueado:", StringComparison.Ordinal)
                ? ns
                : await cluster.ListDeploymentsAsync(ns, EmptyToNull(labelSelector)).ConfigureAwait(false);
        });

    [McpServerTool, Description("Obtém um Deployment (replicas, conditions, imagem, probes).")]
    public Task<string> ObterDeployment(string name, string @namespace = "") =>
        GetTyped("Deployment", name, @namespace);

    [McpServerTool, Description("Lista ReplicaSets de um namespace.")]
    public Task<string> ListarReplicaSets(string @namespace = "", string labelSelector = "") =>
        reader.SafeAsync(async () =>
        {
            var ns = RequireNamespace(@namespace);
            return ns.StartsWith("Bloqueado:", StringComparison.Ordinal)
                ? ns
                : await cluster.ListReplicaSetsAsync(ns, EmptyToNull(labelSelector)).ConfigureAwait(false);
        });

    [McpServerTool, Description("Lista Services de um namespace.")]
    public Task<string> ListarServices(string @namespace = "") =>
        reader.SafeAsync(async () =>
        {
            var ns = RequireNamespace(@namespace);
            return ns.StartsWith("Bloqueado:", StringComparison.Ordinal)
                ? ns
                : await cluster.ListServicesAsync(ns).ConfigureAwait(false);
        });

    [McpServerTool, Description("Obtém um Service.")]
    public Task<string> ObterService(string name, string @namespace = "") =>
        GetTyped("Service", name, @namespace);

    [McpServerTool, Description("Obtém um recurso por kind/name. Secret só retorna metadados.")]
    public Task<string> ObterRecurso(string kind, string name, string @namespace = "") =>
        GetTyped(kind, name, @namespace);

    [McpServerTool, Description("Lista recursos por kind em um namespace.")]
    public Task<string> ListarRecursos(string kind, string @namespace = "", string labelSelector = "") =>
        kind.ToLowerInvariant() switch
        {
            "namespace" or "namespaces" => ListarNamespaces(),
            _ => reader.SafeAsync(async () =>
            {
                var ns = RequireNamespace(@namespace);
                return ns.StartsWith("Bloqueado:", StringComparison.Ordinal)
                    ? ns
                    : await cluster.ListResourcesAsync(kind, ns, EmptyToNull(labelSelector)).ConfigureAwait(false);
            }),
        };

    [McpServerTool, Description("Uso de CPU/memória dos pods (metrics-server ou métricas do Dashboard, se existirem).")]
    public Task<string> UsoRecursosPods(string @namespace = "", string name = "") =>
        reader.SafeAsync(async () =>
        {
            var ns = RequireNamespace(@namespace);
            return ns.StartsWith("Bloqueado:", StringComparison.Ordinal)
                ? ns
                : await cluster.UsoRecursosPodsAsync(ns, EmptyToNull(name)).ConfigureAwait(false);
        });

    private Task<string> GetTyped(string kind, string name, string @namespace) =>
        reader.SafeAsync(async () =>
        {
            var ns = kind.Equals("Namespace", StringComparison.OrdinalIgnoreCase)
                ? name
                : RequireNamespace(@namespace);
            return ns.StartsWith("Bloqueado:", StringComparison.Ordinal)
                ? ns
                : await cluster.GetResourceAsync(kind, name, ns).ConfigureAwait(false);
        });

    private string RequireNamespace(string requested)
    {
        var ns = reader.ResolveNamespace(requested);
        return string.IsNullOrWhiteSpace(ns)
            ? "Bloqueado: informe namespace (ou defina K8S_NAMESPACE)."
            : ns;
    }

    private static string? EmptyToNull(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static string? FirstPodName(string table)
    {
        foreach (var line in table.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("NAME", StringComparison.Ordinal) ||
                line.StartsWith("---", StringComparison.Ordinal) ||
                line.StartsWith("(", StringComparison.Ordinal) ||
                line.StartsWith("Aviso:", StringComparison.Ordinal))
            {
                continue;
            }

            var name = line.Split('|')[0].Trim();
            if (name.Length > 0 && name != "-")
            {
                return name;
            }
        }

        return null;
    }

    private static bool HasRestarts(string pods)
    {
        foreach (var line in pods.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('|');
            if (parts.Length >= 4 && int.TryParse(parts[3].Trim(), out var restarts) && restarts > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static string ClassifyWorkload(string deployments, string pods, string events)
    {
        var text = deployments + "\n" + pods + "\n" + events;
        if (text.Contains("(0 linha", StringComparison.Ordinal) && pods.Contains("(0 linha", StringComparison.Ordinal))
        {
            return "INCONCLUSIVE";
        }

        if (ContainsAny(text, "CrashLoop", "OOMKilled", "ImagePull", "ErrImage", "Error", "Failed"))
        {
            return "FAILED";
        }

        if (HasRestarts(pods) || text.Contains("Warning", StringComparison.OrdinalIgnoreCase) || HasUnready(pods) || HasUnready(deployments))
        {
            return "DEGRADED";
        }

        return "OBSERVED_OK";
    }

    private static bool HasUnready(string table)
    {
        foreach (var line in table.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('|');
            if (parts.Length < 2)
            {
                continue;
            }

            var ready = parts[1].Trim();
            var slash = ready.IndexOf('/');
            if (slash <= 0 || slash == ready.Length - 1)
            {
                continue;
            }

            if (int.TryParse(ready[..slash], out var current) &&
                int.TryParse(ready[(slash + 1)..], out var desired) &&
                desired > 0 &&
                current < desired)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsAny(string text, params string[] tokens) =>
        tokens.Any(token => text.Contains(token, StringComparison.OrdinalIgnoreCase));

    private static string Clip(string text, int max) =>
        text.Length <= max ? text : text[..max] + "\n[truncado] Refine com obter_pod ou logs_pod.";
}
