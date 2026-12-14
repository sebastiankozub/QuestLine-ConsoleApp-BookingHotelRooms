using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console;

/// <summary>
/// The built-in JSON standard: turns each <see cref="SessionOutcome"/> into one JSON object on one line, so a
/// script or another program can read what a line returned or why it failed. It is what the console host
/// writes when the app attached no output; <see cref="CommandeerApp.AddJsonOutput"/> attaches it to any writer.
/// </summary>
/// <remarks>
/// <para>
/// The object has, in this order: <c>line</c>; <c>kind</c> (<c>result</c>, <c>help</c>, <c>exit</c> or
/// <c>parseError</c>, from <see cref="OutcomeKind"/>); <c>request</c> (the request's public properties, or null);
/// then <c>value</c> for a success (the handler's value; <see cref="Unit"/> is null, also inside a value) or <c>error</c> for a
/// failure (<c>code</c>, <c>message</c> and <c>details</c>, each <see cref="ErrorDetail"/> as
/// <c>field</c> and <c>message</c>; empty when there are none).
/// </para>
/// <para>
/// Names are camelCase, enums are written as their names, <see cref="DateOnly"/> as <c>2027-01-15</c>, and text
/// is escaped only where JSON needs it; a lone UTF-16 surrogate is written as <c>\uFFFD</c>. A value or request the
/// serializer cannot write (a cycle, a delegate, a property that throws) throws; the session then gives that output
/// the outcome again as <see cref="Error.Unexpected"/> without the request, which this formatter can write.
/// </para>
/// </remarks>
public sealed class JsonFormatter : IOutputFormatter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(), new UnitAsNull() },
    };

    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = Options.Encoder };

    /// <summary>The outcome as one JSON object, without a trailing newline.</summary>
    /// <param name="outcome">What a line led to.</param>
    /// <returns>One line of JSON.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="outcome"/> is null.</exception>
    /// <exception cref="JsonException">The request or the value cannot be written as JSON, for example a cycle.</exception>
    /// <exception cref="NotSupportedException">The request or the value has a type JSON cannot hold, such as a delegate.</exception>
    public string Format(SessionOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, WriterOptions))
        {
            json.WriteStartObject();
            json.WriteString("line", outcome.Line);
            json.WriteString("kind", JsonNamingPolicy.CamelCase.ConvertName(outcome.Kind.ToString()));
            json.WritePropertyName("request");
            WriteObject(json, outcome.Request);

            if (outcome.Result.IsFailure)
                WriteError(json, outcome.Result.Error);
            else
            {
                json.WritePropertyName("value");
                WriteObject(json, outcome.Result.Value);
            }

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    // by the runtime type, so that a record behind object keeps its properties
    private static void WriteObject(Utf8JsonWriter json, object? value)
    {
        if (value is null)
            json.WriteNullValue();
        else
            JsonSerializer.Serialize(json, value, value.GetType(), Options);
    }

    // Unit means "no value", wherever it appears: at the top or inside a record
    private sealed class UnitAsNull : JsonConverter<Unit>
    {
        public override Unit Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Unit.Value;

        public override void Write(Utf8JsonWriter writer, Unit value, JsonSerializerOptions options) => writer.WriteNullValue();
    }

    private static void WriteError(Utf8JsonWriter json, Error error)
    {
        json.WriteStartObject("error");
        json.WriteString("code", error.Code);
        json.WriteString("message", error.Message);
        json.WriteStartArray("details");

        foreach (var detail in error.Details)
        {
            json.WriteStartObject();
            json.WriteString("field", detail.Field);
            json.WriteString("message", detail.Message);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }
}
