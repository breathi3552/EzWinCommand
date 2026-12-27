using System.Text.Json.Nodes;
using Xunit;

internal static class Wire
{
    public static JsonNode Read(string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contracts", name + ".json")))!;

    // 样本只列客户端依赖的字段与控件，允许新增字段和其他兄弟控件。
    public static void AssertIncludes(JsonNode actual, JsonNode expected)
    {
        Assert.True(Includes(actual, expected), $"实际消息：{actual}\n缺少契约内容：{expected}");
    }

    private static bool Includes(JsonNode? actual, JsonNode? expected) => (actual, expected) switch
    {
        (JsonObject obj, JsonObject fields) => fields.All(field =>
            obj.TryGetPropertyValue(field.Key, out var value) && Includes(value, field.Value)),
        (JsonArray items, JsonArray subset) => subset.All(item => items.Any(value => Includes(value, item))),
        _ => JsonNode.DeepEquals(actual, expected)
    };
}
