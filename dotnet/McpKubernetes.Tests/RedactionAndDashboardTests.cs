using System.Text.Json;
using McpKubernetes.Services;
using McpKubernetes.Services.Dashboard;
using Xunit;

namespace McpKubernetes.Tests;

public class RedactionAndDashboardTests
{
    [Fact]
    public void RedigeJwtEmailCpfESenhaEmLogSintetico()
    {
        const string log =
            "login ok user=ana@exemplo.local cpf=529.982.247-25 token=abc123 " +
            "Authorization: Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxIn0.signature " +
            "password=segredo-sintetico";

        var redacted = SensitiveDataRedactor.Redact(log);

        Assert.DoesNotContain("ana@exemplo.local", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("529.982.247-25", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("segredo-sintetico", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9", redacted, StringComparison.Ordinal);
        Assert.Contains(SensitiveDataRedactor.Marker, redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void ObterPodDashboardNaoDevolveSenhaDeEnv()
    {
        const string json = """
            {
              "objectMeta": { "name": "api-1", "namespace": "apps" },
              "containers": [
                {
                  "name": "api",
                  "env": [
                    { "name": "ASPNETCORE_ENVIRONMENT", "value": "Production" },
                    { "name": "DB_PASSWORD", "value": "senha-sintetica" },
                    { "name": "API_TOKEN", "value": "token-sintetico" }
                  ]
                }
              ]
            }
            """;

        var redacted = DashboardJson.PrettyRedacted(DashboardJson.Parse(json), "Pod");

        Assert.Contains("Production", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("senha-sintetica", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("token-sintetico", redacted, StringComparison.Ordinal);
        Assert.Contains(SensitiveDataRedactor.Marker, redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void YamlNativoRedigeEnvSensivelERemoveManagedFields()
    {
        const string yaml = """
            apiVersion: v1
            kind: Pod
            metadata:
              name: api-1
              managedFields:
              - manager: kube
                operation: Update
            spec:
              containers:
              - name: api
                env:
                - name: DB_PASSWORD
                  value: senha-sintetica
            """;

        var redacted = SensitiveDataRedactor.RedactYaml(yaml);

        Assert.DoesNotContain("senha-sintetica", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("managedFields", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void ListaPodsDashboardLeStatusReadyEPodsEncerrados()
    {
        var running = DashboardJson.Parse("""
            {
              "objectMeta": { "name": "api-1" },
              "podStatus": { "status": "Running", "ready": "1/1" },
              "restartCount": 2
            }
            """);
        var succeeded = DashboardJson.Parse("""
            {
              "objectMeta": { "name": "job-1" },
              "status": "Succeeded",
              "containerStatuses": [ { "name": "job", "ready": true } ]
            }
            """);

        Assert.Equal("1/1", DashboardStatus.PodReady(running));
        Assert.Equal("Running", DashboardStatus.PodPhase(running));
        Assert.Equal("2", DashboardStatus.PodRestarts(running));
        Assert.Equal("Succeeded", DashboardStatus.PodPhase(succeeded));
        Assert.Equal("1/1", DashboardStatus.PodReady(succeeded));
    }

    [Fact]
    public void ReplicaSetEDeploymentDashboardLeemPodsCurrentDesired()
    {
        var replica = DashboardJson.Parse("""
            { "objectMeta": { "name": "api-7d9f" }, "pods": { "current": 2, "desired": 3, "running": 2, "pending": 1 } }
            """);
        var deploy = DashboardJson.Parse("""
            { "objectMeta": { "name": "api" }, "podInfo": { "running": 1, "desired": 2, "failed": 0, "pending": 1 } }
            """);

        Assert.Equal("2/3", DashboardStatus.WorkloadReady(replica));
        Assert.Equal("1/2", DashboardStatus.WorkloadReady(deploy));
        Assert.Equal("1", DashboardStatus.WorkloadUnavailable(deploy));
    }

    [Fact]
    public void TruncamentoAvisaLimiteEComoRefinar()
    {
        var table = KubernetesReader.Table(["NAME"], [["a"], ["b"]]);
        var warned = KubernetesReader.WithTruncation(table, shown: 2, total: 10, limit: 2, "Use prefixo.");

        Assert.Contains("lista truncada", warned, StringComparison.Ordinal);
        Assert.Contains("Exibidas 2 de 10", warned, StringComparison.Ordinal);
        Assert.Contains("Use prefixo.", warned, StringComparison.Ordinal);
    }

    [Fact]
    public void ExtractLogsRedigeJwtNoContent()
    {
        const string raw = """
            { "logs": [ { "timestamp": "2026-01-01T00:00:00Z", "content": "auth Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxIn0.abc" } ] }
            """;

        var logs = DashboardJson.ExtractLogs(raw);

        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9", logs, StringComparison.Ordinal);
        Assert.Contains(SensitiveDataRedactor.Marker, logs, StringComparison.Ordinal);
    }
}
