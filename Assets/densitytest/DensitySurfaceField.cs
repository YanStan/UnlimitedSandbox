
using System;
using System.Collections.Generic;
using UnityEngine;
using Unlimited.HybridWorld;

namespace Unlimited.DensityTest
{
    public enum SurfaceKind
    {
        Top,
        Ceiling,
        WallCut
    }

    [System.Serializable]
    public struct SurfacePoint
    {
        public float y;
        public SurfaceKind kind;
        public float realX;
        public float realZ;
    }

    public sealed class DensitySurfaceField
    {
        public readonly int W;
        public readonly int D;
        public readonly int H;

        // Committed column lists are immutable. The legacy array is a shallow
        // transaction view; local brushes replace lists rather than editing them.
        // Cube entries reference exact runs of those same lists, not copied points.
        private List<SurfacePoint>[] workingColumns;
        private CubicPointStore cubicStore;
        public List<SurfacePoint>[] surfaceCache
        {
            get
            {
                if (workingColumns == null)
                {
                    using var timing = Unlimited.DigTiming.Measure("cubicOpen");
                    workingColumns = cubicStore.Open();
                }
                return workingColumns;
            }
        }
        public bool HasOpenCubicView => workingColumns != null;
        public int StoredCubicBlocks => cubicStore?.Count ?? 0;

        // Snapshot of references only. All hybrid writes must replace the affected
        // list (BrushColumnWindow) or explicitly detach it (CopyWritableColumn).
        public List<SurfacePoint>[] SnapshotColumnReferences()
        {
            return (List<SurfacePoint>[])surfaceCache.Clone();
        }

        public List<SurfacePoint> CopyWritableColumn(int index)
        {
            var columns = surfaceCache;
            var source = columns[index];
            if (source == null) return null;
            var copy = new List<SurfacePoint>(source);
            columns[index] = copy;
            return copy;
        }

        // Must only be called when all brush/mesh jobs and list users have finished.
        public void CommitCubicStorage(WorldChunkKey footprint, int baseY, int padding)
        {
            if (workingColumns == null) return;
            if (cubicStore == null || !cubicStore.Matches(footprint, baseY, padding))
                cubicStore = new CubicPointStore(workingColumns.Length, D, footprint, baseY, padding);
            cubicStore.Commit(workingColumns);
            workingColumns = null;
        }

        // Only for a view that was opened for reading and has not been modified.
        public void ReleaseCubicReadView()
        {
            if (cubicStore != null) workingColumns = null;
        }

        private sealed class CubicPointStore
        {
            private struct Run
            {
                public int start, count;
            }
            // Multiple runs in one cube are allowed: old saves can contain
            // coincident points and non-monotonic legacy order.
            private readonly Dictionary<WorldChunkKey, Dictionary<int, List<Run>>> blocks =
                new Dictionary<WorldChunkKey, Dictionary<int, List<Run>>>();
            private readonly List<WorldChunkKey>[] columnKeys;
            private readonly List<SurfacePoint>[] committed;
            private readonly int depth, baseY, padding;
            private readonly WorldChunkKey footprint;
            private readonly long ox, oz;
            public int Count => blocks.Count;

            public CubicPointStore(int count, int depth, WorldChunkKey footprint, int baseY, int padding)
            {
                this.depth = depth; this.footprint = footprint;
                this.baseY = baseY; this.padding = padding;
                ox = checked(footprint.X * 16 - padding);
                oz = checked(footprint.Z * 16 - padding);
                committed = new List<SurfacePoint>[count];
                columnKeys = new List<WorldChunkKey>[count];
            }

            public bool Matches(WorldChunkKey key, int y, int pad) =>
                footprint.Equals(key) && baseY == y && padding == pad;

            private long Band(SurfacePoint p) => checked((long)Math.Floor(((double)baseY + p.y) / 16d));

            public void Commit(List<SurfacePoint>[] columns)
            {
                int changed = 0, points = 0;
                for (int i = 0; i < columns.Length; i++)
                {
                    var c = columns[i];
                    if (ReferenceEquals(committed[i], c)) continue;
                    changed++;
                    // Prepare the replacement index before modifying existing entries.
                    var next = new Dictionary<WorldChunkKey, List<Run>>();
                    if (c != null && c.Count != 0)
                    {
                        points += c.Count;
                        long x = WorldCoordinates.FloorDiv(checked(ox + i / depth), 16);
                        long z = WorldCoordinates.FloorDiv(checked(oz + i % depth), 16);
                        for (int j = 0; j < c.Count;)
                        {
                            int first = j;
                            long y = Band(c[j++]);
                            while (j < c.Count && Band(c[j]) == y) j++;
                            var key = new WorldChunkKey(x, y, z);
                            if (!next.TryGetValue(key, out var runs)) next.Add(key, runs = new List<Run>());
                            runs.Add(new Run { start = first, count = j - first });
                        }
                    }
                    var oldKeys = columnKeys[i];
                    if (oldKeys != null)
                        foreach (var key in oldKeys)
                        {
                            var entries = blocks[key];
                            entries.Remove(i);
                            if (entries.Count == 0) blocks.Remove(key);
                        }
                    var keys = new List<WorldChunkKey>(next.Count);
                    foreach (var pair in next)
                    {
                        if (!blocks.TryGetValue(pair.Key, out var entries))
                            blocks.Add(pair.Key, entries = new Dictionary<int, List<Run>>());
                        entries.Add(i, pair.Value);
                        keys.Add(pair.Key);
                    }
                    columnKeys[i] = keys;
                    committed[i] = c;
                }
                Unlimited.DigTiming.Count("cubicChangedColumns", changed);
                Unlimited.DigTiming.Count("cubicIndexedPoints", points);
            }

            // Only 576 references for a hybrid footprint, regardless of depth.
            public List<SurfacePoint>[] Open() => (List<SurfacePoint>[])committed.Clone();
        }

        // Local compatibility view for a single brush column. Real solid endpoints
        // are included when an interval crosses the window; no fake caps are added.
        // The untouched prefix/suffix stay in the owning field and are never sanitized.
        public BrushColumnWindow OpenBrushColumn(int index, float bottom, float top,
            DensityWorldConfig config, bool local)
        {
            return new BrushColumnWindow(this, index, bottom, top, config, local);
        }

        public sealed class BrushColumnWindow : IDisposable
        {
            private readonly List<SurfacePoint>[] columns;
            private readonly int index, start, count;
            private readonly List<SurfacePoint> original;
            private readonly bool local;
            private bool committed;

            internal BrushColumnWindow(DensitySurfaceField field, int index, float bottom,
                float top, DensityWorldConfig config, bool local)
            {
                this.index = index; this.local = local;
                if (!local) return;
                columns = field.surfaceCache;
                original = columns[index];
                if (original == null) return;
                // Include the existing brush cleanup tolerance and wall-cut matching halo.
                float pad = Mathf.Max(1f, config.minSolidIntervalHeight + config.mergeGapEps + config.wallCutEpsY + 0.25f);
                int first = Bound(original, bottom - pad, false);
                int last = Bound(original, top + pad, true);
                // If the low boundary cuts a solid interval, include its true bottom.
                for (int i = first - 1; i >= 0; --i)
                {
                    if (original[i].kind == SurfaceKind.WallCut) continue;
                    if (original[i].kind == SurfaceKind.Ceiling) first = i;
                    break;
                }
                // If the high boundary cuts a solid interval, include its true top.
                for (int i = last; i < original.Count; ++i)
                {
                    if (original[i].kind == SurfaceKind.WallCut) continue;
                    if (original[i].kind == SurfaceKind.Top) last = i + 1;
                    break;
                }
                start = first; count = last - first;
                columns[index] = original.GetRange(start, count);
                Unlimited.DigTiming.Count("brushSourcePoints", original.Count);
                Unlimited.DigTiming.Count("brushWindowPoints", count);
                Unlimited.DigTiming.Count("brushLocalColumns", 1);
            }

            private static int Bound(List<SurfacePoint> source, float y, bool upper)
            {
                int lo = 0, hi = source.Count;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    float v = source[mid].y;
                    if (v < y || (upper && v == y)) lo = mid + 1; else hi = mid;
                }
                return lo;
            }

            public void Commit()
            {
                if (!local || committed) return;
                var replacement = columns[index];
                if (original != null)
                {
                    // Build the replacement before publishing it. No temporary view can
                    // leak into the mesher, save system or exception rollback.
                    var merged = new List<SurfacePoint>(original.Count - count + (replacement?.Count ?? 0));
                    for (int i = 0; i < start; ++i) merged.Add(original[i]);
                    if (replacement != null) merged.AddRange(replacement);
                    for (int i = start + count; i < original.Count; ++i) merged.Add(original[i]);
                    columns[index] = merged;
                }
                committed = true;
            }

            public void Dispose()
            {
                if (local && !committed) columns[index] = original;
            }
        }

        private readonly HashSet<Vector3Int> sharpCells = new HashSet<Vector3Int>();
        private readonly Dictionary<Vector3Int,bool> gridSamples = new Dictionary<Vector3Int,bool>();
        // Reserved X addresses in the existing saved sharp-cell array. Real local
        // sample indices are small; the marker retains Y for cube indexing/rebasing.
        private const int GridAirTag = 1000000, GridSolidTag = 2000000;
        public IReadOnlyDictionary<Vector3Int,bool> GridSamples => gridSamples;

        public Vector3Int[] CopySharpCells()
        {
            var copy = new Vector3Int[sharpCells.Count + gridSamples.Count];
            sharpCells.CopyTo(copy);
            int i = sharpCells.Count;
            foreach (var entry in gridSamples)
            {
                var key = entry.Key;
                copy[i++] = new Vector3Int(key.x + (entry.Value ? GridSolidTag : GridAirTag), key.y, key.z);
            }
            return copy;
        }

        public void RestoreSharpCells(Vector3Int[] cells, int shiftY)
        {
            sharpCells.Clear();
            gridSamples.Clear();
            foreach (var cell in cells)
            {
                if (cell.x >= GridAirTag)
                {
                    bool solid = cell.x >= GridSolidTag;
                    MarkGridSample(cell.x - (solid ? GridSolidTag : GridAirTag), cell.y + shiftY, cell.z, solid);
                }
                else sharpCells.Add(new Vector3Int(cell.x, cell.y + shiftY, cell.z));
            }
        }

        public bool HasSharpCells => sharpCells.Count != 0 || gridSamples.Count != 0;
        public bool IsSharpCell(int x, int y, int z) => sharpCells.Contains(new Vector3Int(x,y,z));

        public void MarkGridSample(int x, int y, int z, bool solid)
        {
            if (x < 0 || x >= W || y < 0 || y >= H || z < 0 || z >= D) return;
            gridSamples[new Vector3Int(x,y,z)] = solid;
        }

        public bool HasGridSamplesInBand(int low, int high)
        {
            foreach (var entry in gridSamples)
                if (entry.Key.y >= low && entry.Key.y <= high) return true;
            return false;
        }

        public void MarkBrushCells(DensityDigResult result, bool sharp)
        {
            foreach (var column in result.TouchedColumns)
            {
                // Free-form edits take precedence for the specific samples they edit.
                for (int y = Mathf.CeilToInt(column.minY); gridSamples.Count != 0 && y <= Mathf.FloorToInt(column.maxY); y++)
                    gridSamples.Remove(new Vector3Int(column.x,y,column.z));
                for (int x = column.x - 1; x <= column.x; x++)
                for (int z = column.z - 1; z <= column.z; z++)
                for (int y = Mathf.FloorToInt(column.minY) - 1; y <= Mathf.CeilToInt(column.maxY); y++)
                {
                    var key = new Vector3Int(x,y,z);
                    if (sharp) sharpCells.Add(key); else sharpCells.Remove(key);
                }
            }
        }

        private readonly short[] baseTerrainTop;
        private readonly int noDigBorderVoxels;

        private readonly int terrainBaseLevel;
        private readonly int edgeBlendWidth;
        private readonly int edgeFlatLevel;

        private readonly DensityNoise noise;

        public DensitySurfaceField(DensityWorldConfig config)
        {
            W = config.width;
            D = config.depth;
            H = config.height;

            noDigBorderVoxels = config.noDigBorderVoxels;

            terrainBaseLevel = config.terrainBaseLevel;
            edgeBlendWidth = Math.Max(0, config.edgeBlendWidth);
            edgeFlatLevel = config.edgeFlatLevel;

            noise = new DensityNoise(config.seed);

            workingColumns = new List<SurfacePoint>[W * D];
            baseTerrainTop = new short[W * D];
        }

        public int IDX(int x, int z)
        {
            return x * D + z;
        }

        public bool InBounds(int x, int z)
        {
            return x >= 0 && x < W &&
                   z >= 0 && z < D;
        }

        public bool IsNoDigBorderColumn(int x, int z)
        {
            int b = noDigBorderVoxels;

            return x < b || z < b ||
                   x >= W - b || z >= D - b;
        }

        public bool IsWorldPointInNoDigBorder(
            float worldX, float worldZ)
        {
            return IsNoDigBorderColumn(
                WorldToGridX(worldX),
                WorldToGridZ(worldZ)
            );
        }

        public float ClampY(float y)
        {
            return Mathf.Clamp(y, 0f, H - 1f);
        }

        public float GridToWorldX(int x)
        {
            return x - W * 0.5f;
        }

        public float GridToWorldZ(int z)
        {
            return z - D * 0.5f;
        }

        public int WorldToGridX(float worldX)
        {
            return Mathf.FloorToInt(worldX + W * 0.5f);
        }

        public int WorldToGridZ(float worldZ)
        {
            return Mathf.FloorToInt(worldZ + D * 0.5f);
        }

        // ==============================
        // TERRAIN HEIGHT
        // ==============================

        private double HeightAt(int x, int z)
        {
            const double HILL_WIDTH_XZ = 1.5;

            double sx = x / HILL_WIDTH_XZ;
            double sz = z / HILL_WIDTH_XZ;

            double n = noise.Noise2(
                sx * 0.02,
                sz * 0.02
            );

            double a = Math.Abs(n);
            const double k = 0.8;

            double compressed =
                n * (1.0 / (1.0 + a * k));

            double baseNoise = noise.Noise2(
                sx * 0.004,
                sz * 0.004
            ) * 3.5;

            double h =
                terrainBaseLevel +
                baseNoise +
                compressed * 10.0;

            if (edgeBlendWidth > 0)
            {
                double distToEdge = Math.Min(
                    Math.Min(x, z),
                    Math.Min(W - 1 - x, D - 1 - z)
                );

                double tRaw = Math.Max(
                    0.0,
                    Math.Min(
                        1.0,
                        distToEdge / edgeBlendWidth
                    )
                );

                double t =
                    tRaw * tRaw * (3.0 - 2.0 * tRaw);

                h = edgeFlatLevel +
                    (h - edgeFlatLevel) * t;
            }

            return Math.Max(
                1.0,
                Math.Min(H - 2.0, h)
            );
        }

        // ==============================
        // INITIAL SOLID TERRAIN
        // ==============================

        private void AddTerrainBase(
            int x, int z, double terrainTopY)
        {
            if (!InBounds(x, z))
                return;

            double topY = Math.Max(
                0.0,
                Math.Min(H - 1.0, terrainTopY)
            );

            int index = IDX(x, z);

            baseTerrainTop[index] = (short)topY;

            float realX = GridToWorldX(x);
            float realZ = GridToWorldZ(z);

            surfaceCache[index] =
                new List<SurfacePoint>(2)
                {
                    new SurfacePoint
                    {
                        y = 0f,
                        kind = SurfaceKind.Ceiling,
                        realX = realX,
                        realZ = realZ
                    },

                    new SurfacePoint
                    {
                        y = (float)topY,
                        kind = SurfaceKind.Top,
                        realX = realX,
                        realZ = realZ
                    }
                };
        }

        public void BuildSurfaceCache()
        {
            sharpCells.Clear();
            gridSamples.Clear();
            Array.Clear(
                surfaceCache,
                0,
                surfaceCache.Length
            );

            Array.Clear(
                baseTerrainTop,
                0,
                baseTerrainTop.Length
            );

            for (int x = 0; x < W; x++)
            {
                for (int z = 0; z < D; z++)
                {
                    double h = HeightAt(x, z);

                    AddTerrainBase(x, z, h);
                }
            }
        }

        public int GetBaseTerrainTop(int x, int z)
        {
            if (!InBounds(x, z))
                return 1;

            return baseTerrainTop[IDX(x, z)];
        }

        public float GetFlatWorldY()
        {
            return Mathf.Clamp(
                edgeFlatLevel,
                1f,
                H - 2f
            );
        }
    }
}
