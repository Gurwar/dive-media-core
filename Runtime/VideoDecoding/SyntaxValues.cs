using System.Globalization;

namespace Media.Avc
{
    internal static class SyntaxValues
    {
        internal static int Get(SyntaxStructure syntax, string name, int fallback = 0)
        {
            foreach (var field in syntax.Elements)
                if (field.Name == name) return checked((int)long.Parse(field.Value, CultureInfo.InvariantCulture));
            return fallback;
        }
    }
}
