using System.Text.Json.Nodes;
using Json.Schema;

namespace Procurement.Tests;

public sealed class ContractFixtureTests
{
    [Theory]
    [InlineData("H01")]
    [InlineData("H02")]
    [InlineData("H09")]
    [InlineData("H10")]
    [InlineData("H11")]
    public void Original_contract_fixtures_validate_against_copied_schemas(string contract)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Contracts");
        var request = JsonSchema.FromFile(Path.Combine(root, contract + ".request.schema.json"));
        var response = JsonSchema.FromFile(Path.Combine(root, contract + ".response.schema.json"));
        var options = new EvaluationOptions { RequireFormatValidation = true };
        JsonNode? Fixture(string suffix) => JsonNode.Parse(File.ReadAllText(Path.Combine(root, "Fixtures", contract + suffix)));
        Assert.True(request.Evaluate(Fixture(".valid.json"), options).IsValid);
        Assert.False(request.Evaluate(Fixture(".invalid.json"), options).IsValid);
        Assert.True(response.Evaluate(Fixture(".response.valid.json"), options).IsValid);
    }
}
