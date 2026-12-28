using System;
using System.Collections.Generic;
using KitWorks.TexZero.Core;
using UnityEngine;

namespace KitWorks.TexZero
{
    [Serializable]
    public sealed class TexZeroBakedShaderEntry
    {
        public string ContentHash;
        public LilToonRenderVariant Variant;
        public string EncodingKind = "PackedPalette";
        public int GridWidth;
        public int GridHeight;
        public int PaletteSize;
        public int TotalConstantBytes;
        public bool BilinearFilter;
        public TexZeroBlockFilter BlockFilter = TexZeroBlockFilter.Point1Sample;
        public bool UsedUvRepack;
        public float UvRepackAvgDensity = 1f;
        public float UvRepackMaxDensity = 1f;
        public int ActiveTileCount;
        public int Full1024TileCount;
        public int MidTileCount;
        public int SolidTileCount;
        public string TileStatsSummary;
        public string BakedSlotsSummary;
        public double SrCnnValPsnrGainDb;
        public string Phase9Summary;
        public Shader BakedShader;
    }

    /// <summary>
    /// Stores references to pre-baked BlockBC1 / VQ-BC1 / Adaptive1024 / BlockDCT / PackedPalette / Secondary-Blob shader assets generated in Editor.
    /// Read-only during NDMF build and NDMF real-time preview (zero dynamic .shader generation or AssetDatabase.Refresh).
    /// </summary>
    [CreateAssetMenu(menuName = "TexZero/Baked Shader Cache", fileName = "TexZeroBakedShaderCache")]
    public sealed class TexZeroBakedShaderCache : ScriptableObject
    {
        public List<TexZeroBakedShaderEntry> Entries = new List<TexZeroBakedShaderEntry>();

        public Shader FindBakedShader(string contentHash, LilToonRenderVariant variant)
        {
            TexZeroBakedShaderEntry entry = FindEntry(contentHash, variant);
            return entry != null ? entry.BakedShader : null;
        }

        public TexZeroBakedShaderEntry FindEntry(string contentHash, LilToonRenderVariant variant)
        {
            if (string.IsNullOrEmpty(contentHash) || Entries == null) return null;
            for (int i = 0; i < Entries.Count; i++)
            {
                TexZeroBakedShaderEntry e = Entries[i];
                if (e != null && e.BakedShader != null &&
                    string.Equals(e.ContentHash, contentHash, StringComparison.OrdinalIgnoreCase) &&
                    e.Variant == variant)
                {
                    return e;
                }
            }
            return null;
        }

        public void Upsert(TexZeroBakedShaderEntry entry)
        {
            if (entry == null) return;
            if (Entries == null) Entries = new List<TexZeroBakedShaderEntry>();
            for (int i = 0; i < Entries.Count; i++)
            {
                TexZeroBakedShaderEntry existing = Entries[i];
                if (existing != null &&
                    string.Equals(existing.ContentHash, entry.ContentHash, StringComparison.OrdinalIgnoreCase) &&
                    existing.Variant == entry.Variant)
                {
                    Entries[i] = entry;
                    return;
                }
            }
            Entries.Add(entry);
        }
    }
}
