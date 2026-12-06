using System.Security.Cryptography;
using System.Text.Json;
using TransitPulse.Api.Eta;

if (args is not [var bundle])
{
    Console.Error.WriteLine("Usage: VerifyEtaOnnx <onnx-bundle>");
    return 2;
}

using var manifest = Read("onnx-manifest.json");
var contract = manifest.RootElement;
using (var file = File.OpenRead(Path.Combine(bundle, "parity-fixtures.jsonl")))
{
    var actual = Convert.ToHexString(SHA256.HashData(file));
    var expected = contract.GetProperty("sha256").GetProperty("parity-fixtures.jsonl").GetString();
    if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidDataException("Bundle checksum does not match for parity-fixtures.jsonl.");
    }
}

using var model = OnnxEtaModel.Load(bundle);
var tolerance = contract.GetProperty("tolerance_seconds").GetDouble();
var count = contract.GetProperty("fixtures").GetInt32();
if (!double.IsFinite(tolerance) || tolerance <= 0 || tolerance > 1e-6 || count <= 0)
{
    throw new InvalidDataException("Invalid fixture count, feature count or prediction tolerance.");
}

var ids = new List<string>(count);
var expectedEta = new List<double>(count);
var inputData = new double[checked(count * model.FeatureCount)];
var missingRows = 0;
var offset = 0;
foreach (var line in File.ReadLines(Path.Combine(bundle, "parity-fixtures.jsonl")))
{
    using var fixture = JsonDocument.Parse(line);
    var row = fixture.RootElement;
    var id = row.GetProperty("id").GetString() ?? throw new InvalidDataException("Fixture id is missing.");
    var raw = row.GetProperty("features");
    var expected = row.GetProperty("encoded");
    if (ids.Count >= count || raw.EnumerateObject().Count() != model.FeatureCount || expected.GetArrayLength() != model.FeatureCount)
    {
        throw new InvalidDataException($"Unexpected feature width or fixture count at {id}.");
    }

    var values = new Dictionary<string, double>(StringComparer.Ordinal);
    foreach (var feature in raw.EnumerateObject())
    {
        if (feature.Value.ValueKind == JsonValueKind.Null)
        {
            continue;
        }

        values.Add(feature.Name, feature.Value.ValueKind switch
        {
            JsonValueKind.True => 1,
            JsonValueKind.False => 0,
            _ => feature.Value.GetDouble(),
        });
    }

    var vector = model.Encode(values);
    var hasMissing = false;
    for (var index = 0; index < vector.Length; index++)
    {
        var encoded = vector[index];
        var reference = expected[index];
        var matches = reference.ValueKind == JsonValueKind.Null
            ? double.IsNaN(encoded)
            : double.IsFinite(encoded) && encoded == reference.GetDouble();
        if (!matches)
        {
            throw new InvalidDataException($"Feature parity failed for column {index} at {id}.");
        }

        hasMissing |= double.IsNaN(encoded);
        inputData[offset++] = encoded;
    }

    missingRows += hasMissing ? 1 : 0;
    ids.Add(id);
    expectedEta.Add(row.GetProperty("expected_eta_seconds").GetDouble());
}

if (ids.Count != count || missingRows == 0 || missingRows == count)
{
    throw new InvalidDataException("Expected all fixtures, including both complete and partially missing inputs.");
}

var eta = model.Predict(inputData, count);
var maximumError = 0.0;
for (var index = 0; index < count; index++)
{
    var error = Math.Abs(eta[index] - expectedEta[index]);
    if (!double.IsFinite(error) || error > tolerance)
    {
        throw new InvalidDataException($"Prediction parity exceeded tolerance at {ids[index]}: {error:G9} s.");
    }

    maximumError = Math.Max(maximumError, error);
}

Console.WriteLine(FormattableString.Invariant(
    $".NET ONNX parity: {count} rows, {missingRows} with missing inputs, maximum error {maximumError:G9} s."));
return 0;

JsonDocument Read(string name) => JsonDocument.Parse(File.ReadAllText(Path.Combine(bundle, name)));
