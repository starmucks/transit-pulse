using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using OrtSessionOptions = Microsoft.ML.OnnxRuntime.SessionOptions;

namespace TransitPulse.Api.Eta;

internal sealed class OnnxEtaModel(
    InferenceSession session, string version, string schemaVersion, OnnxEtaModel.Field[] fields) : IDisposable
{
    private const string Input = "features";
    private const string Output = "eta_seconds";
    private readonly HashSet<string> _names = fields.Select(field => field.Name).ToHashSet(StringComparer.Ordinal);

    public string Version { get; } = version;
    public string SchemaVersion { get; } = schemaVersion;
    public int FeatureCount => fields.Length;

    public static OnnxEtaModel Load(string directory)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "onnx-manifest.json")));
        var contract = manifest.RootElement;
        var digests = contract.GetProperty("sha256");
        var schemaBytes = ReadVerified(directory, digests, "feature-schema.json");
        using var schema = JsonDocument.Parse(schemaBytes);
        using var training = JsonDocument.Parse(ReadVerified(directory, digests, "training-manifest.json"));
        var version = ReadName(contract, "model_version");
        var schemaVersion = ReadName(contract, "feature_schema_version");
        if (ReadName(training.RootElement, "version") != version
            || ReadName(schema.RootElement, "version") != schemaVersion
            || !string.Equals(
                Convert.ToHexString(SHA256.HashData(schemaBytes)),
                ReadName(training.RootElement, "feature_schema_sha256"),
                StringComparison.OrdinalIgnoreCase)
            || ReadName(contract, "input") != Input
            || ReadName(contract, "output") != Output)
        {
            throw new InvalidDataException("ETA bundle versions, feature checksum or tensor names disagree.");
        }

        var fields = schema.RootElement.GetProperty("features").EnumerateObject().Select(field => new Field(
            field.Name, ReadName(field.Value, "type"), ReadName(field.Value, "missing") == "required")).ToArray();
        if (fields.Length == 0 || fields.Any(field => field.Type is not ("number" or "integer" or "boolean"))
            || fields.Select(field => field.Name).Distinct(StringComparer.Ordinal).Count() != fields.Length)
        {
            throw new InvalidDataException("ETA feature schema has unsupported or duplicate fields.");
        }

        using var options = new OrtSessionOptions { IntraOpNumThreads = 2 };
        var session = new InferenceSession(ReadVerified(directory, digests, "model.onnx"), options);
        try
        {
            var metadata = session.ModelMetadata.CustomMetadataMap;
            if (metadata["model_version"] != version
                || metadata["feature_schema_version"] != schemaVersion
                || JsonSerializer.Deserialize<string[]>(metadata["feature_order"]) is not { } order
                || !order.SequenceEqual(fields.Select(field => field.Name), StringComparer.Ordinal)
                || !HasTensor(session.InputMetadata, Input, fields.Length)
                || !HasTensor(session.OutputMetadata, Output, 1))
            {
                throw new InvalidDataException("ETA model metadata, feature order or tensor shapes disagree.");
            }

            return new OnnxEtaModel(session, version, schemaVersion, fields);
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    public double[] Encode(IReadOnlyDictionary<string, double> values)
    {
        foreach (var name in values.Keys)
        {
            if (!_names.Contains(name))
            {
                throw new ArgumentException($"Unknown feature: {name}.", nameof(values));
            }
        }

        var encoded = new double[fields.Length];
        for (var index = 0; index < fields.Length; index++)
        {
            var field = fields[index];
            if (!values.TryGetValue(field.Name, out var value))
            {
                if (field.Required)
                {
                    throw new KeyNotFoundException($"Missing required feature: {field.Name}.");
                }

                encoded[index] = double.NaN;
                continue;
            }

            if (!double.IsFinite(value)
                || (field.Type == "boolean" && value is not (0 or 1))
                || (field.Type == "integer" && value != Math.Truncate(value)))
            {
                throw new ArgumentException($"Invalid value for feature: {field.Name}.", nameof(values));
            }

            encoded[index] = value;
        }

        return encoded;
    }

    public double[] Predict(double[] features, int count)
    {
        using var tensor = OrtValue.CreateTensorValueFromMemory<double>(features, [count, FeatureCount]);
        using var run = new RunOptions();
        using var result = session.Run(run, new Dictionary<string, OrtValue>(StringComparer.Ordinal) { [Input] = tensor }, [Output]);
        var eta = result[0].GetTensorDataAsSpan<double>().ToArray();
        if (eta.Length != count || eta.Any(value => !double.IsFinite(value) || value < 0))
        {
            throw new InvalidDataException("ETA model returned an invalid prediction.");
        }

        return eta;
    }

    public void Dispose() => session.Dispose();

    private static bool HasTensor(IReadOnlyDictionary<string, NodeMetadata> metadata, string name, int width) =>
        metadata.Count == 1 && metadata.TryGetValue(name, out var node)
        && node.ElementType == typeof(double) && node.Dimensions is [< 0, var columns] && columns == width;

    private static string ReadName(JsonElement json, string name) =>
        json.GetProperty(name).GetString() is { Length: > 0 } value
            ? value
            : throw new InvalidDataException($"Missing bundle field: {name}.");

    private static byte[] ReadVerified(string directory, JsonElement digests, string name)
    {
        var bytes = File.ReadAllBytes(Path.Combine(directory, name));
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), ReadName(digests, name), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"ETA bundle checksum does not match for {name}.");
        }

        return bytes;
    }

    internal sealed record Field(string Name, string Type, bool Required);
}
