using System.Text.Json.Nodes;
using Json.Schema;

namespace Procurement.Api;

public sealed class ContractSchemas
{
    private readonly Dictionary<string, JsonSchema> schemas;
    public ContractSchemas(IWebHostEnvironment environment)
    {
        schemas = Directory.GetFiles(Path.Combine(environment.ContentRootPath, "Contracts"), "*.schema.json").ToDictionary(path => Path.GetFileNameWithoutExtension(path), path => JsonSchema.FromFile(path));
    }
    public bool Valid(string contract, string direction, JsonNode? payload) => schemas[$"{contract}.{direction}.schema"].Evaluate(payload, new EvaluationOptions { RequireFormatValidation = true }).IsValid;
}
