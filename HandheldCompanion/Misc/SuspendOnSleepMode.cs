using Newtonsoft.Json;
using System;
using System.Globalization;

namespace HandheldCompanion.Misc;

public enum SuspendOnSleepMode
{
    Inherit = 0,
    On = 1,
    Off = 2
}

public sealed class SuspendOnSleepModeConverter : JsonConverter<SuspendOnSleepMode>
{
    public override SuspendOnSleepMode ReadJson(JsonReader reader, Type objectType, SuspendOnSleepMode existingValue, bool hasExistingValue, JsonSerializer serializer)
    {
        // Legacy false meant no opt-in; let those profiles inherit the device setting.
        if (reader.TokenType == JsonToken.Boolean)
            return Equals(reader.Value, true) ? SuspendOnSleepMode.On : SuspendOnSleepMode.Inherit;

        if (reader.TokenType is JsonToken.Integer or JsonToken.String
            && Enum.TryParse(Convert.ToString(reader.Value, CultureInfo.InvariantCulture), true, out SuspendOnSleepMode mode)
            && Enum.IsDefined(mode))
            return mode;

        if (reader.TokenType is JsonToken.StartArray or JsonToken.StartObject)
            reader.Skip();
        return SuspendOnSleepMode.Inherit;
    }

    public override void WriteJson(JsonWriter writer, SuspendOnSleepMode value, JsonSerializer serializer)
    {
        writer.WriteValue((int)value);
    }
}
