
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Mathematics;

namespace Unlimited.DensityTest
{
    public struct NativeSurfacePoint
    {
        public float y;
        public SurfaceKind kind;

        public float realX;
        public float realZ;
    }

    public struct NativeSurfaceColumn
    {
        public int start;
        public int count;

        public byte hasWallCuts;
        // Local snapshots keep signed-distance intervals and the wall interpolation
        // sequence separate. Ordinary/test-world snapshots retain the old layout.
        public byte separateWallPoints;
        public int wallStart, wallCount;
    }

    public sealed class DensityNativeData : IDisposable
    {
        public int W { get; private set; }
        public int D { get; private set; }
        public int H { get; private set; }

        public NativeArray<NativeSurfaceColumn> Columns;

        public NativeArray<NativeSurfacePoint> Points;
        private int usedPoints;
        private readonly Dictionary<int,int> editedCapacity = new Dictionary<int,int>();

        public bool IsCreated =>
            Columns.IsCreated && Points.IsCreated;

        public DensityNativeData(
            DensitySurfaceField field,
            Allocator allocator = Allocator.Persistent)
        {
            W = field.W;
            D = field.D;
            H = field.H;

            int columnCount = W * D;
            int pointCount = 0;

            // Count all surface points.

            for (int i = 0; i < columnCount; i++)
            {
                var column = field.surfaceCache[i];

                if (column != null)
                    pointCount += column.Count;
            }

            // Allocate Burst-compatible memory.

            try
            {
                Columns =
                    new NativeArray<NativeSurfaceColumn>(
                        columnCount,
                        allocator
                    );

                Points =
                    new NativeArray<NativeSurfacePoint>(
                        pointCount,
                        allocator
                    );

                CopySurfaceData(field);
                usedPoints = pointCount;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private DensityNativeData(int w, int d, int h)
        {
            W = w; D = d; H = h;
        }

        // Read-only index for a single immutable mesh-generation transaction.
        // No artificial floor/ceiling at a band boundary: retain the exact nearest
        // solid endpoints and the original wall interpolation neighbours.
        public sealed class WindowIndex
        {
            private sealed class ColumnIndex
            {
                public List<SurfacePoint> source;
                public readonly List<(SurfacePoint bottom, SurfacePoint top)> intervals = new List<(SurfacePoint, SurfacePoint)>();
                public bool sorted = true, hasWalls, legacyCullSafe = true;
            }
            private readonly DensitySurfaceField field;
            private readonly ColumnIndex[] index;

            // Weak keys allow obsolete copy-on-write lists and their indexes to be collected.
            // Only the hybrid path opts in; ordinary density test fields mutate lists in place.
            private static readonly ConditionalWeakTable<List<SurfacePoint>, ColumnIndex> sharedIndexes =
                new ConditionalWeakTable<List<SurfacePoint>, ColumnIndex>();
            public int IndexedColumns { get; private set; }
            public int ReusedColumns { get; private set; }

            public WindowIndex(DensitySurfaceField field, bool reuseImmutableColumns = false)
            {
                this.field = field;
                var columns = field.surfaceCache;
                index = new ColumnIndex[columns.Length];
                int indexedPoints = 0;
                using var timing = Unlimited.DigTiming.Measure("sectionIndex");
                for (int i = 0; i < index.Length; i++)
                {
                    var source = columns[i];
                    if (source == null || source.Count == 0) continue;
                    if (reuseImmutableColumns && sharedIndexes.TryGetValue(source, out var cached))
                    {
                        index[i] = cached;
                        ReusedColumns++;
                        continue;
                    }
                    var entry = BuildColumnIndex(source);
                    if (reuseImmutableColumns) sharedIndexes.Add(source, entry);
                    index[i] = entry;
                    IndexedColumns++;
                    indexedPoints += source.Count;
                }
                Unlimited.DigTiming.Count("sectionIndexBuilt", IndexedColumns);
                Unlimited.DigTiming.Count("sectionIndexReused", ReusedColumns);
                Unlimited.DigTiming.Count("sectionIndexPoints", indexedPoints);
            }

            private static ColumnIndex BuildColumnIndex(List<SurfacePoint> source)
            {
                var entry = new ColumnIndex { source = source };
                SurfacePoint bottom = default;
                bool open = false;
                for (int j = 0; j < source.Count; j++)
                {
                    var p = source[j];
                    if (float.IsNaN(p.y) || float.IsInfinity(p.y) || (j > 0 && p.y < source[j-1].y)) entry.sorted = false;
                    if (p.kind == SurfaceKind.WallCut) entry.hasWalls = true;
                    if (p.kind == SurfaceKind.Ceiling) { bottom = p; open = true; continue; }
                    if (p.kind != SurfaceKind.Top || !open) continue;
                    open = false;
                    bool meshInterval = (double)p.y > (double)bottom.y + 0.000001;
                    // Preserve the old uniform-section filter exactly, even around its epsilon.
                    if (meshInterval != !(p.y <= bottom.y + 0.000001)) entry.legacyCullSafe = false;
                    if (meshInterval) entry.intervals.Add((bottom,p));
                }
                return entry;
            }

            public bool SectionCouldContainSurface(int y)
            {
                int lo = y - 2, hi = y + 17;
                bool allSolid = lo >= 0 && hi < field.H, allAir = true;
                foreach (var c in index)
                {
                    bool solid = false, intersects = false;
                    if (c != null)
                    {
                        if (c.sorted && c.legacyCullSafe)
                        {
                            for (int j = FirstTopAtLeast(c, lo); j < c.intervals.Count; j++)
                            {
                                var interval = c.intervals[j];
                                if (interval.bottom.y > hi) break;
                                intersects = true;
                                if (interval.bottom.y <= lo && interval.top.y >= hi) solid = true;
                            }
                        }
                        else
                        {
                            // Malformed/legacy ordering: use the original scan, never guess.
                            bool hasBottom = false;
                            float bottom = 0;
                            foreach (var point in c.source)
                            {
                                if (point.kind == SurfaceKind.Ceiling) { bottom = point.y; hasBottom = true; continue; }
                                if (point.kind != SurfaceKind.Top || !hasBottom) continue;
                                hasBottom = false;
                                if (point.y <= bottom + 0.000001) continue;
                                if (bottom <= lo && point.y >= hi) solid = true;
                                if (bottom <= hi && point.y >= lo) intersects = true;
                            }
                        }
                    }
                    allSolid &= solid;
                    allAir &= !intersects;
                    if (!allSolid && !allAir) return true;
                }
                return !allSolid && !allAir;
            }

            private static NativeSurfacePoint Native(SurfacePoint p) => new NativeSurfacePoint
            { y = p.y, kind = p.kind, realX = p.realX, realZ = p.realZ };

            private static int FirstTopAtLeast(ColumnIndex c, double y)
            {
                int lo = 0, hi = c.intervals.Count;
                while (lo < hi) { int mid = lo + (hi-lo)/2; if (c.intervals[mid].top.y < y) lo = mid+1; else hi = mid; }
                return lo;
            }
            private static int FirstPoint(ColumnIndex c, double y, bool upper)
            {
                int lo = 0, hi = c.source.Count;
                while (lo < hi) { int mid = lo + (hi-lo)/2; double v = c.source[mid].y; if (v < y || (upper && v == y)) lo = mid+1; else hi = mid; }
                return lo;
            }

            public DensityNativeData Build(int minY, int maxY, Allocator allocator = Allocator.Persistent)
            {
                if (maxY < minY) throw new ArgumentException("Invalid density window");
                var output = new DensityNativeData(field.W, field.D, field.H);
                var points = new List<NativeSurfacePoint>(index.Length * 4);
                try
                {
                    output.Columns = new NativeArray<NativeSurfaceColumn>(index.Length, allocator);
                    for (int i = 0; i < index.Length; i++)
                    {
                        var c = index[i];
                        if (c == null) continue;
                        var col = new NativeSurfaceColumn { start = points.Count, hasWallCuts = (byte)(c.hasWalls ? 1 : 0) };
                        if (!c.sorted)
                        {
                            // Unexpected legacy ordering: preserve the original sampler semantics.
                            foreach (var p in c.source) points.Add(Native(p));
                            col.count = points.Count-col.start;
                        }
                        else
                        {
                            int first = FirstTopAtLeast(c, minY);
                            // Nearest interval below the window, every intersecting interval,
                            // and the nearest interval above the window are sufficient.
                            for (int j = Math.Max(0,first-1); j < c.intervals.Count; j++)
                            {
                                var interval = c.intervals[j];
                                points.Add(Native(interval.bottom)); points.Add(Native(interval.top));
                                if (interval.bottom.y > maxY) break;
                            }
                            col.count = points.Count-col.start;
                            col.separateWallPoints = 1;
                            if (c.hasWalls)
                            {
                                // The sampler can interpolate across a long empty gap, so retain
                                // the immediate original points on BOTH sides, not clipped copies.
                                int a = Math.Max(0, FirstPoint(c,minY-0.500001,false)-1);
                                int b = Math.Min(c.source.Count, FirstPoint(c,maxY+0.500001,true)+1);
                                col.wallStart = points.Count;
                                for (int j = a; j < b; j++) points.Add(Native(c.source[j]));
                                col.wallCount = points.Count-col.wallStart;
                            }
                        }
                        output.Columns[i] = col;
                    }
                    output.Points = new NativeArray<NativeSurfacePoint>(points.Count, allocator);
                    for (int i = 0; i < points.Count; i++) output.Points[i] = points[i];
                    output.usedPoints = points.Count;
                    return output;
                }
                catch { output.Dispose(); throw; }
            }
        }

        private void CopySurfaceData(
            DensitySurfaceField field)
        {
            int offset = 0;

            for (int x = 0; x < W; x++)
            {
                for (int z = 0; z < D; z++)
                {
                    int index = field.IDX(x, z);

                    var source =
                        field.surfaceCache[index];

                    int count =
                        source != null ? source.Count : 0;

                    byte hasWallCuts = 0;

                    for (int i = 0; i < count; i++)
                    {
                        var point = source[i];

                        Points[offset + i] =
                            new NativeSurfacePoint
                            {
                                y = point.y,
                                kind = point.kind,
                                realX = point.realX,
                                realZ = point.realZ
                            };

                        if (point.kind == SurfaceKind.WallCut)
                            hasWallCuts = 1;
                    }

                    Columns[index] =
                        new NativeSurfaceColumn
                        {
                            start = offset,
                            count = count,
                            hasWallCuts = hasWallCuts
                        };

                    offset += count;
                }
            }
        }

        public void RefreshColumns(DensitySurfaceField field, List<DensityTouchedColumn> touched)
        {
            foreach (var item in touched)
            {
                int index = IDX(item.x, item.z);
                var source = field.surfaceCache[index];
                int count = source == null ? 0 : source.Count;
                var column = Columns[index];
                int capacity = editedCapacity.TryGetValue(index, out int reserved) ? reserved : column.count;
                if (count > capacity)
                {
                    capacity = Math.Max(count, Math.Max(4, capacity * 2));
                    int required = checked(usedPoints + capacity);
                    if (required > Points.Length)
                    {
                        int length = Math.Max(required, Points.Length + Math.Max(1024, Points.Length / 4));
                        var replacement = new NativeArray<NativeSurfacePoint>(length, Allocator.Persistent);
                        NativeArray<NativeSurfacePoint>.Copy(Points, replacement, usedPoints);
                        Points.Dispose();
                        Points = replacement;
                    }
                    column.start = usedPoints;
                    usedPoints = required;
                }
                editedCapacity[index] = capacity;
                column.count = count;
                column.hasWallCuts = 0;
                for (int i = 0; i < count; i++)
                {
                    var point = source[i];
                    Points[column.start + i] = new NativeSurfacePoint { y = point.y, kind = point.kind, realX = point.realX, realZ = point.realZ };
                    if (point.kind == SurfaceKind.WallCut) column.hasWallCuts = 1;
                }
                Columns[index] = column;
            }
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

        public float2 GridToWorld(int x, int z)
        {
            return new float2(
                x - W * 0.5f,
                z - D * 0.5f
            );
        }

        public void Dispose()
        {
            if (Columns.IsCreated)
                Columns.Dispose();

            if (Points.IsCreated)
                Points.Dispose();

            Columns = default;
            Points = default;
        }
    }
}
