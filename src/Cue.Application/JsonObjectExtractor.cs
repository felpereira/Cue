namespace Cue.Application;

/// <summary>Cuts the first balanced JSON object out of an LLM answer that may carry stray text or extra braces after it.</summary>
public static class JsonObjectExtractor
{
    public static string First(string text)
    {
        var start = text.IndexOf('{');
        if (start < 0)
        {
            return text;
        }

        var depth = 0;
        var inString = false;
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (inString)
            {
                if (c == '\\') { i++; }
                else if (c == '"') { inString = false; }
            }
            else if (c == '"') { inString = true; }
            else if (c == '{') { depth++; }
            else if (c == '}' && --depth == 0) { return text[start..(i + 1)]; }
        }

        return text[start..];
    }
}
