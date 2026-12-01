using UnityEngine;

namespace Diagnostics
{
    /// <summary>Reusable logging configuration for components on the same GameObject.</summary>
    [DisallowMultipleComponent]
    public sealed class LogSettings : MonoBehaviour
    {
        [SerializeField] private bool useColors = true;
        [SerializeField, Tooltip("Include detailed diagnostic output, such as container box trees.")]
        private bool includeDetails = true;

        public bool UseColors { get { return useColors; } set { useColors = value; } }
        public bool IncludeDetails { get { return includeDetails; } set { includeDetails = value; } }

        public Logger CreateLogger(string category, UnityEngine.Object context = null)
        {
            return new Logger(category, context, useColors);
        }
    }
}
