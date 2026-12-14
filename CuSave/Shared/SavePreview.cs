using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace CuSave.Runtime;

internal readonly struct SavePreview {
    internal readonly int Layer, Character;
    internal readonly string Elapsed;
    internal SavePreview(JObject data) {
        if (data.Value<int?>("biome") == null || data["body"] == null || data["items"] == null)
            throw new InvalidDataException("单人存档数据不完整。");
        Layer = data.Value<int>("biome");
        int chr = data.Value<int?>("character") ?? 0;
        Character = chr < 0 || chr > 2 ? 0 : chr;
        double time = data.Value<double?>("runTime") ?? 0;
        Elapsed = TimeSpan.FromSeconds(time).ToString(@"hh\:mm\:ss");
    }
}
