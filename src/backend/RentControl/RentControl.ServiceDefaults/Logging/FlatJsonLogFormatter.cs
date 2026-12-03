using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Serilog.Events;
using Serilog.Formatting;

namespace RentControl.ServiceDefaults.Logging;

/// <summary>
/// Форматирует события Serilog в плоский однострочный JSON для stdout.
/// </summary>
public sealed class FlatJsonLogFormatter : ITextFormatter
{
    private static readonly HashSet<string> PromotedProperties =
    [
        CorrelationConstants.ServicePropertyName,
        CorrelationConstants.TraceIdPropertyName,
        CorrelationConstants.CorrelationIdPropertyName,
    ];

    public void Format(LogEvent logEvent, TextWriter output)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();

            writer.WriteString("timestamp", logEvent.Timestamp.UtcDateTime.ToString("O"));
            writer.WriteString("level", logEvent.Level.ToString());

            WritePromotedString(writer, logEvent, CorrelationConstants.ServicePropertyName);
            WritePromotedString(writer, logEvent, CorrelationConstants.TraceIdPropertyName);
            WritePromotedString(writer, logEvent, CorrelationConstants.CorrelationIdPropertyName);

            writer.WriteString("message", logEvent.RenderMessage(CultureInfo.InvariantCulture));

            if (logEvent.Exception is not null)
                writer.WriteString("exception", logEvent.Exception.ToString());

            foreach (var (name, value) in logEvent.Properties)
            {
                if (PromotedProperties.Contains(name))
                    continue;

                writer.WritePropertyName(name);
                WritePropertyValue(writer, value);
            }

            writer.WriteEndObject();
        }

        output.WriteLine(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    private static void WritePromotedString(Utf8JsonWriter writer, LogEvent logEvent, string name)
    {
        if (
            logEvent.Properties.TryGetValue(name, out var prop)
            && prop is ScalarValue { Value: string str }
            && !string.IsNullOrWhiteSpace(str)
        )
        {
            writer.WriteString(name, str);
        }
    }

    private static void WritePropertyValue(Utf8JsonWriter writer, LogEventPropertyValue value)
    {
        switch (value)
        {
            case ScalarValue scalar:
                WriteScalar(writer, scalar.Value);
                break;

            case SequenceValue sequence:
                writer.WriteStartArray();
                foreach (var item in sequence.Elements)
                    WritePropertyValue(writer, item);
                writer.WriteEndArray();
                break;

            case StructureValue structure:
                writer.WriteStartObject();
                foreach (var prop in structure.Properties)
                {
                    writer.WritePropertyName(prop.Name);
                    WritePropertyValue(writer, prop.Value);
                }
                writer.WriteEndObject();
                break;

            case DictionaryValue dictionary:
                writer.WriteStartObject();
                foreach (var (key, val) in dictionary.Elements)
                {
                    writer.WritePropertyName(key.Value?.ToString() ?? string.Empty);
                    WritePropertyValue(writer, val);
                }
                writer.WriteEndObject();
                break;

            default:
                writer.WriteStringValue(value.ToString());
                break;
        }
    }

    private static void WriteScalar(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string s:
                writer.WriteStringValue(s);
                break;
            case bool b:
                writer.WriteBooleanValue(b);
                break;
            case int i:
                writer.WriteNumberValue(i);
                break;
            case long l:
                writer.WriteNumberValue(l);
                break;
            case uint ui:
                writer.WriteNumberValue(ui);
                break;
            case ulong ul:
                writer.WriteNumberValue(ul);
                break;
            case float f:
                writer.WriteNumberValue(f);
                break;
            case double d:
                writer.WriteNumberValue(d);
                break;
            case decimal m:
                writer.WriteNumberValue(m);
                break;
            case DateTime dt:
                writer.WriteStringValue(dt.ToUniversalTime().ToString("O"));
                break;
            case DateTimeOffset dto:
                writer.WriteStringValue(dto.UtcDateTime.ToString("O"));
                break;
            case Guid g:
                writer.WriteStringValue(g.ToString());
                break;
            default:
                writer.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture));
                break;
        }
    }
}
