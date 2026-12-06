using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;

if (args is not [var bundle])
{
    Console.Error.WriteLine("Usage: VerifyEtaOnnx <onnx-bundle>");
    return 2;
}

using var manifest = Read("onnx-manifest.json");
var contract = manifest.RootElement;
string[] bundleFiles = ["model.onnx", "feature-schema.json", "training-manifest.json", "parity-fixtures.jsonl"];
foreach (var name in bundleFiles)
{
    using var file = File.OpenRead(Path.Combine(bundle, name));
    var actual = Convert.ToHexString(SHA256.HashData(file));
    var expected = contract.GetProperty("sha256").GetProperty(name).GetString();
    if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidDataException($"Bundle checksum does not match for {name}.");
    }
}

using var schema = Read("feature-schema.json");
using var training = Read("training-manifest.json");
var fields = schema.RootElement.GetProperty("features").EnumerateObject().Select(field => (
    field.Name,
    Type: field.Value.GetProperty("type").GetString(),
    Required: field.Value.GetProperty("missing").GetString() == "required")).ToArray();
var version = contract.GetProperty("model_version").GetString();
var schemaVersion = contract.GetProperty("feature_schema_version").GetString();
if (training.RootElement.GetProperty("version").GetString() != version
    || schema.RootElement.GetProperty("version").GetString() != schemaVersion
    || !string.Equals(
        training.RootElement.GetProperty("feature_schema_sha256").GetString(),
        contract.GetProperty("sha256").GetProperty("feature-schema.json").GetString(),
        StringComparison.OrdinalIgnoreCase))
{
    throw new InvalidDataException("Bundle versions or the training schema checksum do not agree.");
}

using var options = new SessionOptions { IntraOpNumThreads = 2 };
using var session = new InferenceSession(Path.Combine(bundle, "model.onnx"), options);
var metadata = session.ModelMetadata.CustomMetadataMap;
if (metadata["model_version"] != version
    || metadata["feature_schema_version"] != schemaVersion
    || JsonSerializer.Deserialize<string[]>(metadata["feature_order"]) is not { } order
    || !order.SequenceEqual(fields.Select(field => field.Name), StringComparer.Ordinal))
{
    throw new InvalidDataException("ONNX feature order or versions differ from the bundle.");
}

var tolerance = contract.GetProperty("tolerance_seconds").GetDouble();
var count = contract.GetProperty("fixtures").GetInt32();
if (!double.IsFinite(tolerance) || tolerance <= 0 || tolerance > 1e-6 || count <= 0 || fields.Length == 0)
{
    throw new InvalidDataException("Invalid fixture count, feature count or prediction tolerance.");
}

var ids = new List<string>(count);
var expectedEta = new List<double>(count);
var inputData = new double[checked(count * fields.Length)];
var missingRows = 0;
var offset = 0;
foreach (var line in File.ReadLines(Path.Combine(bundle, "parity-fixtures.jsonl")))
{
    using var fixture = JsonDocument.Parse(line);
    var row = fixture.RootElement;
    var id = row.GetProperty("id").GetString() ?? throw new InvalidDataException("Fixture id is missing.");
    var raw = row.GetProperty("features");
    var expected = row.GetProperty("encoded");
    if (ids.Count >= count || raw.EnumerateObject().Count() != fields.Length || expected.GetArrayLength() != fields.Length)
    {
        throw new InvalidDataException($"Unexpected feature width or fixture count at {id}.");
    }

    var hasMissing = false;
    for (var index = 0; index < fields.Length; index++)
    {
        var (name, type, required) = fields[index];
        var value = raw.GetProperty(name);
        var encoded = (type, value.ValueKind) switch
        {
            (_, JsonValueKind.Null) when !required => double.NaN,
            ("boolean", JsonValueKind.True) => 1,
            ("boolean", JsonValueKind.False) => 0,
            ("integer", JsonValueKind.Number) when value.TryGetInt64(out var number) => number,
            ("number", JsonValueKind.Number) => value.GetDouble(),
            _ => throw new InvalidDataException($"Invalid value for {name} at {id}."),
        };
        var reference = expected[index];
        var matches = reference.ValueKind == JsonValueKind.Null
            ? double.IsNaN(encoded)
            : double.IsFinite(encoded) && encoded == reference.GetDouble();
        if (!matches)
        {
            throw new InvalidDataException($"Feature parity failed for {name} at {id}.");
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

var input = contract.GetProperty("input").GetString()!;
var output = contract.GetProperty("output").GetString()!;
using var tensor = OrtValue.CreateTensorValueFromMemory<double>(inputData, [count, fields.Length]);
using var run = new RunOptions();
using var result = session.Run(run, new Dictionary<string, OrtValue>(StringComparer.Ordinal) { [input] = tensor }, [output]);
var eta = result[0].GetTensorDataAsSpan<double>();
if (eta.Length != count)
{
    throw new InvalidDataException("ONNX Runtime did not return one prediction per fixture.");
}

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
