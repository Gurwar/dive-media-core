using System;
using UnityEngine;

namespace Diagnostics
{
    /// <summary>Reusable category logging with optional colours. Every message is logged.</summary>
    public sealed class Logger
    {
        private readonly UnityEngine.Object context;
        public string Category { get; private set; }
        public bool UseColors { get; set; }

        public Logger(string category, UnityEngine.Object context = null, bool useColors = true)
        {
            if (string.IsNullOrWhiteSpace(category)) throw new ArgumentException("A log category is required.", nameof(category));
            Category = category;
            this.context = context;
            UseColors = useColors;
        }

        public void Log(string message, string color = "#55CFFF")
        {
            string line = "[" + Category + "] " + (message ?? string.Empty);
            if (UseColors)
            {
                if (!IsHexColor(color)) throw new ArgumentException("Use a #RRGGBB hex colour.", nameof(color));
                line = "<color=" + color + ">" + Escape(line) + "</color>";
            }
            Debug.Log(line, context);
        }

        public void Exception(Exception exception)
        {
            if (exception == null) throw new ArgumentNullException(nameof(exception));
            Log(exception.Message, "#FF6B6B");
            Debug.LogException(exception, context);
        }

        private static bool IsHexColor(string color)
        {
            if (color == null || color.Length != 7 || color[0] != '#') return false;
            for (int i = 1; i < color.Length; i++)
                if (!Uri.IsHexDigit(color[i])) return false;
            return true;
        }

        private static string Escape(string value)
        {
            return value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
