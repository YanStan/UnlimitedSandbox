
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unlimited.DensityTest
{
    public sealed class DensityMeshPipeline : IDisposable
    {
        private readonly DensitySurfaceField field;

        private DensityNativeData nativeData;
        private readonly bool localSections;
        private DensityNativeData.WindowIndex windowIndex;
        private readonly Dictionary<Vector3Int, float[]> cubicSamples = new Dictionary<Vector3Int, float[]>();
        private const int CubeSize = 16;
        private const int MaxCachedCubes = 128;

        private static int FloorCube(int n) => n >= 0 ? n / CubeSize : (n + 1) / CubeSize - 1;

        private float[] GetCube(Vector3Int key)
        {
            if (cubicSamples.TryGetValue(key, out var values)) return values;
            if (cubicSamples.Count >= MaxCachedCubes) cubicSamples.Clear();
            using (var samples = new NativeArray<float>(CubeSize * CubeSize * CubeSize, Allocator.TempJob))
            {
                var job = new DensitySamplingJob { Columns = nativeData.Columns, Points = nativeData.Points,
                    Densities = samples, WorldWidth = field.W, WorldDepth = field.D, WorldHeight = field.H,
                    GridOrigin = new int3(key.x, key.y, key.z) * CubeSize, GridSize = new int3(CubeSize) };
                job.Schedule(samples.Length, 64).Complete();
                values = samples.ToArray();
            }
            cubicSamples.Add(key, values);
            return values;
        }

        private void FillFromCubes(int3 origin, int3 size, NativeArray<float> target)
        {
            int3 end = origin + size;
            for (int cx = FloorCube(origin.x); cx <= FloorCube(end.x - 1); cx++)
            for (int cy = FloorCube(origin.y); cy <= FloorCube(end.y - 1); cy++)
            for (int cz = FloorCube(origin.z); cz <= FloorCube(end.z - 1); cz++)
            {
                var values = GetCube(new Vector3Int(cx, cy, cz));
                int3 b = new int3(cx, cy, cz) * CubeSize;
                int3 lo = math.max(origin, b), hi = math.min(end, b + CubeSize);
                for (int x = lo.x; x < hi.x; x++)
                for (int y = lo.y; y < hi.y; y++)
                for (int z = lo.z; z < hi.z; z++)
                    target[((x-origin.x)*size.y+y-origin.y)*size.z+z-origin.z] =
                        values[((x-b.x)*CubeSize+y-b.y)*CubeSize+z-b.z];
            }
        }

        public int TotalSections { get; private set; }
        public int DualSections { get; private set; }
        public double SharpMaskMilliseconds { get; private set; }

        public long TotalDensitySamples { get; private set; }
        public long TotalCells { get; private set; }

        public long TotalVertices { get; private set; }
        public long TotalTriangles { get; private set; }

        public double TotalJobsMilliseconds
        {
            get;
            private set;
        }

        public double TotalAssemblyMilliseconds
        {
            get;
            private set;
        }

        public DensityMeshPipeline(
            DensitySurfaceField field, bool localSections = false)
        {
            this.field = field;
            this.localSections = localSections;
            if (localSections) windowIndex = new DensityNativeData.WindowIndex(field);
            else nativeData = new DensityNativeData(field, Allocator.Persistent);
        }

        public Mesh BuildChunkMesh(
            int startX,
            int startY,
            int startZ,
            int endX,
            int endY,
            int endZ)
        {
            int3 faceOrigin = new int3(
                startX,
                startY,
                startZ
            );

            int3 faceSize = new int3(
                endX - startX,
                endY - startY,
                endZ - startZ
            );

            if (math.any(faceSize <= 0))
                return null;

            // Include one additional layer of cells
            // for shared chunk boundaries.

            int3 cellOrigin = faceOrigin - 1;
            int3 cellSize = faceSize + 1;

            // Each cell requires its eight corners.

            int3 densityOrigin = cellOrigin - 1;
            int3 densitySize = cellSize + 3;

            int densityCount = checked(
                densitySize.x *
                densitySize.y *
                densitySize.z
            );

            int cellCount = checked(
                cellSize.x *
                cellSize.y *
                cellSize.z
            );

            int faceCount = checked(
                faceSize.x *
                faceSize.y *
                faceSize.z
            );

            NativeArray<float> densities = default;
            NativeArray<byte> sharpMask = default;

            NativeArray<DensityCellVertex>
                cellVertices = default;

            NativeArray<DensityCellFaces>
                faces = default;

            NativeArray<int> vertexRemap = default;

            JobHandle lastHandle = default;

            try
            {
                densities = new NativeArray<float>(
                    densityCount,
                    Allocator.TempJob,
                    NativeArrayOptions.UninitializedMemory
                );

                cellVertices =
                    new NativeArray<DensityCellVertex>(
                        cellCount,
                        Allocator.TempJob,
                        NativeArrayOptions.UninitializedMemory
                    );

                faces =
                    new NativeArray<DensityCellFaces>(
                        faceCount,
                        Allocator.TempJob,
                        NativeArrayOptions.UninitializedMemory
                    );

                vertexRemap = new NativeArray<int>(
                    cellCount,
                    Allocator.TempJob,
                    NativeArrayOptions.UninitializedMemory
                );

                var timer =
                    System.Diagnostics.Stopwatch.StartNew();

                // JOB 1: Calculate density.

                if (localSections)
                {
                    // GetCube evaluates complete aligned 16^3 cubes, so include their
                    // full Y extent, not merely the face window. Cached values remain
                    // valid across overlapping sections of the same immutable field.
                    int minY = FloorCube(densityOrigin.y) * CubeSize;
                    int maxY = FloorCube(densityOrigin.y + densitySize.y - 1) * CubeSize + CubeSize - 1;
                    using (Unlimited.DigTiming.Measure("sectionNative"))
                        nativeData = windowIndex.Build(minY, maxY);
                    Unlimited.DigTiming.Count("sectionNativePoints",nativeData.Points.Length);
                    try { FillFromCubes(densityOrigin, densitySize, densities); }
                    finally { nativeData.Dispose(); nativeData = null; }
                }
                else FillFromCubes(densityOrigin, densitySize, densities);

                // Explicit block edits override cave wall-cut blended signs only at
                // the edited lattice sample. The density columns still carry the edit.
                foreach (var entry in field.GridSamples)
                {
                    var k = entry.Key;
                    int3 d = new int3(k.x,k.y,k.z) - densityOrigin;
                    if (math.any(d < 0) || math.any(d >= densitySize)) continue;
                    densities[(d.x * densitySize.y + d.y) * densitySize.z + d.z] = entry.Value ? -0.5f : 0.5f;
                }

                // JOB 2: Surface Nets for all cells; replace only marked sharp cells.
                bool hasSharp = false;
                var maskTimer = System.Diagnostics.Stopwatch.StartNew();
                if (field.HasSharpCells)
                {
                    sharpMask = new NativeArray<byte>(cellCount, Allocator.TempJob);
                    for (int i = 0; i < cellCount; i++)
                    {
                        int3 c = cellOrigin + new int3(i / (cellSize.y * cellSize.z), i / cellSize.z % cellSize.y, i % cellSize.z);
                        bool sharp = field.IsSharpCell(c.x, c.y, c.z);
                        sharpMask[i] = (byte)(sharp ? 1 : 0);
                        hasSharp |= sharp;
                    }
                    // Each edited sample owns eight surrounding dual cells. Their
                    // vertices sit at the cell midpoint, so its six voxel faces
                    // are exactly on the 1 m grid (shared by both adjacent blocks).
                    foreach (var entry in field.GridSamples)
                    {
                        var k = entry.Key;
                        int3 sample = new int3(k.x,k.y,k.z) - cellOrigin;
                        for (int dx = -1; dx <= 0; dx++)
                        for (int dy = -1; dy <= 0; dy++)
                        for (int dz = -1; dz <= 0; dz++)
                        {
                            int3 c = sample + new int3(dx,dy,dz);
                            if (math.any(c < 0) || math.any(c >= cellSize)) continue;
                            sharpMask[(c.x*cellSize.y+c.y)*cellSize.z+c.z] = 2;
                            hasSharp = true;
                        }
                    }
                }
                SharpMaskMilliseconds += maskTimer.Elapsed.TotalMilliseconds;
                var smoothJob = new DensitySurfaceNetsJob
                {
                    Densities = densities, CellVertices = cellVertices,
                    DensityGridOrigin = densityOrigin, DensityGridSize = densitySize,
                    CellGridOrigin = cellOrigin, CellGridSize = cellSize,
                    WorldWidth = field.W, WorldDepth = field.D
                };
                lastHandle = smoothJob.Schedule(cellCount, 64, lastHandle);
                if (hasSharp)
                {
                    DualSections++;
                    var dualJob = new DualContouringPipelineJob
                    {
                        SharpMask = sharpMask,
                        Densities = densities,
                        CellVertices = cellVertices,
                        DensityGridOrigin = densityOrigin,
                        DensityGridSize = densitySize,
                        CellGridOrigin = cellOrigin,
                        CellGridSize = cellSize,
                        WorldWidth = field.W,
                        WorldDepth = field.D
                    };
                    lastHandle = dualJob.Schedule(cellCount, 64, lastHandle);
                }

                // JOB 3: Generate faces.

                var facesJob = new DensityFacesJob
                {
                    Densities = densities,

                    CellVertices = cellVertices,

                    Faces = faces,

                    DensityGridOrigin = densityOrigin,
                    DensityGridSize = densitySize,

                    CellGridOrigin = cellOrigin,
                    CellGridSize = cellSize,

                    FaceGridOrigin = faceOrigin,
                    FaceGridSize = faceSize
                };

                lastHandle = facesJob.Schedule(
                    faceCount,
                    64,
                    lastHandle
                );

                // Wait for the entire dependency chain.

                lastHandle.Complete();

                timer.Stop();

                TotalJobsMilliseconds +=
                    timer.Elapsed.TotalMilliseconds;

                TotalSections++;
                TotalDensitySamples += densityCount;
                TotalCells += cellCount;

                // Assemble the final Unity mesh.

                timer.Restart();

                Mesh mesh = AssembleMeshCore(
                    cellVertices,
                    faces,
                    vertexRemap
                );

                if (mesh) { TotalVertices += mesh.vertexCount; TotalTriangles += (long)mesh.GetIndexCount(0) / 3; }
                timer.Stop();

                TotalAssemblyMilliseconds +=
                    timer.Elapsed.TotalMilliseconds;

                return mesh;
            }
            finally
            {
                // Ensure no job is using native memory
                // before releasing it.

                lastHandle.Complete();

                if (sharpMask.IsCreated) sharpMask.Dispose();

                if (vertexRemap.IsCreated)
                    vertexRemap.Dispose();

                if (faces.IsCreated)
                    faces.Dispose();

                if (cellVertices.IsCreated)
                    cellVertices.Dispose();

                if (densities.IsCreated)
                    densities.Dispose();
            }
        }

        // Pre-sampled cave field: use the very same smooth-cell, face and mesh
        // assembly implementation as digging. Face ownership is by lattice edge,
        // not by the first vertex of a triangle (which depends on winding).
        public static Mesh BuildSampledChunkMesh(float[] field, Vector3Int key,
            Dictionary<Vector3Int, float[]> neighbors, out int seamQuads)
        {
            if (field == null || field.Length != 8000) throw new ArgumentException("Expected 20 cubed samples");
            seamQuads = 0;
            var densityOrigin = new int3(-2);
            var densitySize = new int3(20);
            var cellOrigin = new int3(-1);
            var cellSize = new int3(18);
            var faceSize = new int3(17);
            using (var densities = new NativeArray<float>(field, Allocator.TempJob))
            using (var cells = new NativeArray<DensityCellVertex>(5832, Allocator.TempJob))
            using (var faces = new NativeArray<DensityCellFaces>(4913, Allocator.TempJob))
            using (var remap = new NativeArray<int>(5832, Allocator.TempJob))
            {
                var handle = new DensitySurfaceNetsJob {
                    Densities = densities, CellVertices = cells,
                    DensityGridOrigin = densityOrigin, DensityGridSize = densitySize,
                    CellGridOrigin = cellOrigin, CellGridSize = cellSize,
                    WorldWidth = 0, WorldDepth = 0
                }.Schedule(cells.Length, 64);
                try {
                    handle = new DensityFacesJob {
                        Densities = densities, CellVertices = cells, Faces = faces,
                        DensityGridOrigin = densityOrigin, DensityGridSize = densitySize,
                        CellGridOrigin = cellOrigin, CellGridSize = cellSize,
                        FaceGridOrigin = int3.zero, FaceGridSize = faceSize
                    }.Schedule(faces.Length, 64, handle);
                } finally { using (Unlimited.DigTiming.Measure("54.meshJobsWait")) handle.Complete(); }
                // The extra positive layer is needed only on exposed boundaries.
                // Internal edges belong to the section containing their anchor.
                using (Unlimited.DigTiming.Measure("54.faceOwnership")) {
                var faceArray = faces;
                for (int i = 0; i < faces.Length; i++) {
                    int x = i / 289, y = i / 17 % 17, z = i % 17;
                    if (x == 16 || y == 16 || z == 16) {
                        var next = key + new Vector3Int(x == 16 ? 1 : 0, y == 16 ? 1 : 0, z == 16 ? 1 : 0);
                        if (neighbors.ContainsKey(next)) { faceArray[i] = default; continue; }
                    }
                    if (x == 0 || y == 0 || z == 0 || x == 16 || y == 16 || z == 16) {
                        var f = faces[i]; seamQuads += f.xFace.active + f.yFace.active + f.zFace.active;
                    }
                }
                }
                return AssembleMeshCore(cells, faces, remap);
            }
        }

        // Persistent buffers may survive more than four frames.
        public sealed class SampledMeshRequest : IDisposable
        {
            NativeArray<float> densities;
            NativeArray<DensityCellVertex> cells;
            NativeArray<DensityCellFaces> faces;
            NativeArray<int> remap;
            JobHandle handle;
            bool disposed, consumed;
            public bool IsCompleted => handle.IsCompleted;
            public SampledMeshRequest(float[] field)
            {
                if (field == null || field.Length != 8000) throw new ArgumentException("Expected 20 cubed samples");
                try {
                    densities = new NativeArray<float>(field, Allocator.Persistent);
                    cells = new NativeArray<DensityCellVertex>(5832, Allocator.Persistent);
                    faces = new NativeArray<DensityCellFaces>(4913, Allocator.Persistent);
                    remap = new NativeArray<int>(5832, Allocator.Persistent);
                    handle = new DensitySurfaceNetsJob {
                        Densities = densities, CellVertices = cells,
                        DensityGridOrigin = new int3(-2), DensityGridSize = new int3(20),
                        CellGridOrigin = new int3(-1), CellGridSize = new int3(18),
                        WorldWidth = 0, WorldDepth = 0
                    }.Schedule(cells.Length, 64);
                    handle = new DensityFacesJob {
                        Densities = densities, CellVertices = cells, Faces = faces,
                        DensityGridOrigin = new int3(-2), DensityGridSize = new int3(20),
                        CellGridOrigin = new int3(-1), CellGridSize = new int3(18),
                        FaceGridOrigin = int3.zero, FaceGridSize = new int3(17)
                    }.Schedule(faces.Length, 64, handle);
                    JobHandle.ScheduleBatchedJobs();
                } catch { Dispose(); throw; }
            }
            public Mesh Finish(Vector3Int key, Dictionary<Vector3Int,float[]> neighbors, out int seamQuads)
            {
                if (disposed || consumed || !IsCompleted) throw new InvalidOperationException("Mesh request not ready");
                consumed = true;
                seamQuads = 0;
                using (Unlimited.DigTiming.Measure("61.completeReady")) handle.Complete();
                // The extra positive layer is needed only on exposed boundaries.
                // Internal edges belong to the section containing their anchor.
                using (Unlimited.DigTiming.Measure("54.faceOwnership")) {
                var faceArray = faces;
                for (int i = 0; i < faces.Length; i++) {
                    int x = i / 289, y = i / 17 % 17, z = i % 17;
                    if (x == 16 || y == 16 || z == 16) {
                        var next = key + new Vector3Int(x == 16 ? 1 : 0, y == 16 ? 1 : 0, z == 16 ? 1 : 0);
                        if (neighbors.ContainsKey(next)) { faceArray[i] = default; continue; }
                    }
                    if (x == 0 || y == 0 || z == 0 || x == 16 || y == 16 || z == 16) {
                        var f = faces[i]; seamQuads += f.xFace.active + f.yFace.active + f.zFace.active;
                    }
                }
                }
                return AssembleMeshCore(cells, faces, remap);
            }
            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                handle.Complete();
                if (remap.IsCreated) remap.Dispose();
                if (faces.IsCreated) faces.Dispose();
                if (cells.IsCreated) cells.Dispose();
                if (densities.IsCreated) densities.Dispose();
            }
        }

        private static Mesh AssembleMeshCore(
            NativeArray<DensityCellVertex> cellVertices,
            NativeArray<DensityCellFaces> faces,
            NativeArray<int> vertexRemap)
        {
            using var profile54 = Unlimited.DigTiming.Measure("54.meshAssemblyTotal");
            var vertices = new List<Vector3>();

            var triangles = new List<int>();

            var uvs = new List<Vector2>();

            using (Unlimited.DigTiming.Measure("54.vertexRemap")) {
            // Convert sparse cell indices into
            // compact mesh vertex indices.

            for (int i = 0;
                 i < cellVertices.Length;
                 i++)
            {
                DensityCellVertex cell =
                    cellVertices[i];

                if (cell.active == 0)
                {
                    vertexRemap[i] = -1;
                    continue;
                }

                vertexRemap[i] = vertices.Count;

                Vector3 position = new Vector3(
                    cell.position.x,
                    cell.position.y,
                    cell.position.z
                );

                vertices.Add(position);

                uvs.Add(
                    new Vector2(
                        position.x * 0.2f,
                        position.z * 0.2f
                    )
                );
            }

            }
            using (Unlimited.DigTiming.Measure("54.triangleAssembly")) {
            // Convert quads into triangles.

            for (int i = 0; i < faces.Length; i++)
            {
                DensityCellFaces cellFaces =
                    faces[i];

                AppendQuad(
                    cellFaces.xFace,
                    vertexRemap,
                    triangles
                );

                AppendQuad(
                    cellFaces.yFace,
                    vertexRemap,
                    triangles
                );

                AppendQuad(
                    cellFaces.zFace,
                    vertexRemap,
                    triangles
                );
            }

            }
            if (triangles.Count == 0)
                return null;

            Mesh mesh;
            using (Unlimited.DigTiming.Measure("54.meshUpload")) {
            mesh = new Mesh();

            mesh.indexFormat = IndexFormat.UInt32;

            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetUVs(0, uvs);

            }
            using (Unlimited.DigTiming.Measure("normals")) mesh.RecalculateNormals();
            mesh.RecalculateBounds();


            return mesh;
        }

        private static void AppendQuad(
            DensityQuad quad,
            NativeArray<int> vertexRemap,
            List<int> triangles)
        {
            if (quad.active == 0)
                return;

            int i0 = vertexRemap[quad.vertices.x];
            int i1 = vertexRemap[quad.vertices.y];
            int i2 = vertexRemap[quad.vertices.z];
            int i3 = vertexRemap[quad.vertices.w];

            if (i0 < 0 ||
                i1 < 0 ||
                i2 < 0 ||
                i3 < 0)
            {
                return;
            }

            if (quad.reversed == 0)
            {
                triangles.Add(i0);
                triangles.Add(i1);
                triangles.Add(i2);

                triangles.Add(i0);
                triangles.Add(i2);
                triangles.Add(i3);
            }
            else
            {
                triangles.Add(i0);
                triangles.Add(i2);
                triangles.Add(i1);

                triangles.Add(i0);
                triangles.Add(i3);
                triangles.Add(i2);
            }
        }

        public void RefreshNativeData(List<DensityTouchedColumn> touched = null)
        {
            cubicSamples.Clear();
            if (localSections) { windowIndex = new DensityNativeData.WindowIndex(field); return; }
            if (touched != null) { nativeData.RefreshColumns(field, touched); return; }
            var replacement = new DensityNativeData(
                field,
                Allocator.Persistent
            );

            nativeData?.Dispose();

            nativeData = replacement;
        }

        public void PrintStatistics()
        {
            Debug.Log(
                "[DensityMeshPipeline] Hybrid Surface Nets / Dual Contouring Statistics\n" +

                $"Processed sections: {TotalSections}\n" +
                $"Dual Contouring sections: {DualSections}\n" +
                $"Skipped Dual Contouring: {TotalSections - DualSections}\n" +
                $"Sharp mask time (included in Jobs): {SharpMaskMilliseconds:F2} ms\n" +

                $"Density samples: {TotalDensitySamples}\n" +

                $"Processed cells: {TotalCells}\n" +

                $"Vertices: {TotalVertices}\n" +

                $"Triangles: {TotalTriangles}\n" +

                $"Total Jobs time: " +
                $"{TotalJobsMilliseconds:F2} ms\n" +

                $"Mesh assembly time: " +
                $"{TotalAssemblyMilliseconds:F2} ms\n" +

                $"Total pipeline time: " +
                $"{TotalJobsMilliseconds + TotalAssemblyMilliseconds:F2} ms"
            );
        }

        public void ResetStatistics()
        {
            TotalSections = 0;
            DualSections = 0;
            SharpMaskMilliseconds = 0;

            TotalDensitySamples = 0;
            TotalCells = 0;

            TotalVertices = 0;
            TotalTriangles = 0;

            TotalJobsMilliseconds = 0.0;
            TotalAssemblyMilliseconds = 0.0;
        }

        public void Dispose()
        {
            cubicSamples.Clear();
            nativeData?.Dispose();
            nativeData = null;
            windowIndex = null;
        }
    }
}
