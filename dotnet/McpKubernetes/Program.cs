using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using McpKubernetes.Services;
using McpKubernetes.Services.Dashboard;
using McpKubernetes.Tools;

var builder = Host.CreateEmptyApplicationBuilder(settings: null);

builder.Logging.AddConsole(options =>
{
    options.LogToStandardErrorThreshold = LogLevel.Trace;
});

builder.Services.AddSingleton<McpConfig>();
builder.Services.AddSingleton<KubernetesReader>();
builder.Services.AddSingleton<NativeClusterOps>();
builder.Services.AddSingleton<DashboardClusterOps>();
builder.Services.AddSingleton<IClusterOps, ClusterOpsRouter>();
builder.Services.AddSingleton<KubernetesTools>();
builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInstructions =
            "Especialista em Kubernetes corporativo (somente leitura). " +
            "Antes de concluir: 1) ContextoAtual para saber o cluster, " +
            "2) DiagnosticarWorkload no namespace e workload do sintoma, " +
            "3) só então ObterPod/LogsPod se o veredito pedir detalhe. " +
            "Nunca aplique, delete, faça scale, restart ou exec. " +
            "Não leia valores de Secret. Se a correção exigir escrita, apenas recomende.";
    })
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
