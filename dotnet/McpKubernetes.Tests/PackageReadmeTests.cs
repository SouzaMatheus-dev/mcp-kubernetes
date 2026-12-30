using System.Reflection;
using System.Text;
using ModelContextProtocol.Server;
using Xunit;

namespace McpKubernetes.Tests;

public class PackageReadmeTests
{
    [Fact]
    public void ReadmeDoPacoteCitaCadaFerramenta()
    {
        var readme = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "README.md"));
        var names = typeof(McpKubernetes.Tools.KubernetesTools).Assembly
            .GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Select(ToolName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(names);
        var missing = names.Where(name => !readme.Contains(name!, StringComparison.Ordinal)).ToList();
        Assert.True(missing.Count == 0, "README.md do pacote não cita: " + string.Join(", ", missing));
    }

    private static string? ToolName(MethodInfo method)
    {
        var attribute = method.GetCustomAttribute<McpServerToolAttribute>();
        if (attribute is null)
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(attribute.Name) ? ToSnakeCase(method.Name) : attribute.Name;
    }

    private static string ToSnakeCase(string name)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c) && i > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }
}
