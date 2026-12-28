#region

using System;
using System.Globalization;
using UnityEngine;

#endregion

namespace FailCake.VMF
{
    public static class VMFUtils
    {
        public static float[] ParseAxis(string axis) {
            if (string.IsNullOrEmpty(axis)) throw new ArgumentNullException(nameof(axis), "Axis cannot be empty");

            try
            {
                string[] parts = axis.Split(new[] { '[', ']', ' ' }, StringSplitOptions.RemoveEmptyEntries);

                if (parts.Length < 5) throw new FormatException($"Invalid axis '{axis}' -> got {parts.Length} instead of 5");

                float x = float.Parse(parts[0], CultureInfo.InvariantCulture);
                float y = float.Parse(parts[1], CultureInfo.InvariantCulture);
                float z = float.Parse(parts[2], CultureInfo.InvariantCulture);
                
                float translation = float.Parse(parts[3], CultureInfo.InvariantCulture);
                float scale = float.Parse(parts[4], CultureInfo.InvariantCulture);

                if (Mathf.Approximately(scale, 0F))
                {
                    Debug.LogWarning($"Axis '{axis}' has no scale!");
                    scale = 1.0F;
                }

                return new[] { x, y, z, translation, scale };
            }
            catch (Exception ex) when (!(ex is FormatException))
            {
                throw new FormatException($"Error parsing axis '{axis}': {ex.Message}", ex);
            }
        }
        
        public static Vector3 ParseVector(string text) {
            if (string.IsNullOrEmpty(text))
            {
                Debug.LogWarning("Vector is empty");
                return Vector3.zero;
            }

            try
            {
                string cleaned = text.Trim('"', ' ', '\t')
                    .Replace("[", "")
                    .Replace("]", "")
                    .Trim();

                string[] parts = cleaned.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

                if (parts.Length < 3)
                {
                    Debug.LogError($"Invalid vector '{text}' -> got {parts.Length} instead of 3");
                    return Vector3.zero;
                }

                if (float.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out float x) &&
                    float.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out float y) &&
                    float.TryParse(parts[2], NumberStyles.Any, CultureInfo.InvariantCulture, out float z))
                {
                    return new Vector3(x, y, z);
                }

                Debug.LogError($"Failed to parse vector '{text}'");
                return Vector3.zero;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error parsing vector '{text}': {ex.Message}");
                return Vector3.zero;
            }
        }

        public static VMFLayer GetLayer(string material) {
            if (string.IsNullOrEmpty(material)) return VMFLayer.LAYER_0;

            try
            {
                string[] parts = material.Split(new[] { '_', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) return VMFLayer.LAYER_0;

                string last = parts[^1];
                if (int.TryParse(last, out int layer))
                {
                    int index = Mathf.Clamp(layer, (int)VMFLayer.LAYER_0, (int)VMFLayer.COUNT - 1);
                    
                    return (VMFLayer)index;
                }

                return VMFLayer.LAYER_0;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error getting layer '{material}': {ex.Message}");
                return VMFLayer.LAYER_0;
            }
        }
    }
}