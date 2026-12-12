using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unlimited.Caves
{
    // One cache per cave world. Keys are immutable original module assets,
    // not generated/clipped meshes, transforms, or world coordinates.
    // Only the main thread touches the dictionaries or Mesh objects.
    internal sealed class CaveSourceSnapshots69
    {
        internal sealed class Snapshot
        {
            internal readonly Vector3[] Vertices, Normals;
            internal readonly Vector2[] UV;
            internal readonly int[][] Submeshes;
            internal readonly int[] Triangles;
            internal readonly long Bytes;
            internal readonly int WorkerMs;

            internal Snapshot(Vector3[] vertices, Vector3[] normals, Vector2[] uv,
                int[][] submeshes, int[] triangles, int workerMs)
            {
                Vertices = vertices;
                Normals = normals;
                UV = uv;
                Submeshes = submeshes;
                Triangles = triangles;
                WorkerMs = workerMs;
                Bytes = 12L * vertices.Length + 12L * normals.Length + 8L * uv.Length;
                foreach (var indices in submeshes) Bytes += 4L * indices.Length;
                if (submeshes.Length != 1 || !ReferenceEquals(triangles, submeshes[0]))
                    Bytes += 4L * triangles.Length;
            }
        }

        sealed class Entry
        {
            internal Snapshot Data;
            internal long Stamp;
        }

        const long ByteLimit = 48L * 1024 * 1024;
        const int EntryLimit = 64, PendingLimit = 2;
        readonly Dictionary<Mesh, Entry> cache = new();
        readonly Dictionary<Mesh, Task<Snapshot>> pending = new();
        readonly HashSet<Mesh> fallback = new();
        readonly List<Mesh> completed = new();
        long bytes, stamp;

        internal bool TryGet(Mesh mesh, bool defer, out Snapshot snapshot)
        {
            if (cache.TryGetValue(mesh, out var entry))
            {
                entry.Stamp = ++stamp;
                snapshot = entry.Data;
                Unlimited.DigTiming.Count("69.cacheHit", 1);
                ReportState();
                return true;
            }

            if (pending.TryGetValue(mesh, out var task))
            {
                if (!task.IsCompleted && defer)
                {
                    snapshot = null;
                    Unlimited.DigTiming.Count("69.snapshotPending", 1);
                    ReportState();
                    return false;
                }
                // Only the existing explicit synchronous Refresh/rollback may wait.
                using (Unlimited.DigTiming.Measure("69.syncWait"))
                    snapshot = Finish(mesh, task);
                if (snapshot != null)
                {
                    ReportState();
                    return true;
                }
            }

            Harvest();
            if (!defer || fallback.Contains(mesh))
            {
                // Compatibility fallback preserves the previous mesh read path.
                using (Unlimited.DigTiming.Measure("69.syncSnapshot"))
                    snapshot = ReadLegacy(mesh);
                Unlimited.DigTiming.Count("69.snapshotFallback", 1);
                Store(mesh, snapshot);
                ReportState();
                return true;
            }

            snapshot = null;
            if (pending.Count >= PendingLimit)
            {
                Unlimited.DigTiming.Count("69.queueFull", 1);
                ReportState();
                return false;
            }

            Mesh.MeshDataArray data = default;
            bool acquired = false;
            Task<Snapshot> work;
            try
            {
                using (Unlimited.DigTiming.Measure("69.snapshotAcquire"))
                    data = Mesh.AcquireReadOnlyMeshData(mesh);
                acquired = true;
                // The worker owns this read-only view and releases it even on error.
                // No UnityEngine.Object, Transform, Renderer or Collider access.
                work = Task.Run(() =>
                {
                    try { return ReadData(data[0]); }
                    finally { data.Dispose(); }
                });
            }
            catch (Exception ex)
            {
                if (acquired) data.Dispose();
                MarkFallback(mesh, ex);
                ReportState();
                return false; // next retry uses the old synchronous path
            }
            pending.Add(mesh, work);
            // Observe failures even if this module is no longer requested.
            work.ContinueWith(t => { var ignored = t.Exception; },
                TaskContinuationOptions.OnlyOnFaulted);
            Unlimited.DigTiming.Count("69.snapshotScheduled", 1);
            ReportState();
            return false;
        }

        void Harvest()
        {
            completed.Clear();
            foreach (var pair in pending)
                if (pair.Value.IsCompleted) completed.Add(pair.Key);
            foreach (var mesh in completed) Finish(mesh, pending[mesh]);
            completed.Clear();
        }

        Snapshot Finish(Mesh mesh, Task<Snapshot> task)
        {
            pending.Remove(mesh);
            try
            {
                var data = task.GetAwaiter().GetResult();
                Store(mesh, data);
                Unlimited.DigTiming.Count("69.snapshotReady", 1);
                Unlimited.DigTiming.Count("69.snapshotWorkerMs", data.WorkerMs);
                return data;
            }
            catch (Exception ex)
            {
                MarkFallback(mesh, ex);
                return null;
            }
        }

        void MarkFallback(Mesh mesh, Exception ex)
        {
            if (fallback.Add(mesh))
            {
                Unlimited.DigTiming.Note("[CaveSnapshot69] " + mesh.name + " " + ex.GetType().Name + ": " +
                    ex.Message.Replace('\r', ' ').Replace('\n', ' '));
                UnityEngine.Debug.LogWarning("[CaveSnapshot69] Using legacy read for " +
                    mesh.name + ": " + ex.Message);
            }
        }

        void Store(Mesh mesh, Snapshot snapshot)
        {
            if (cache.TryGetValue(mesh, out var old)) bytes -= old.Data.Bytes;
            cache[mesh] = new Entry { Data = snapshot, Stamp = ++stamp };
            bytes += snapshot.Bytes;
            // Existing tasks keep their managed arrays alive independently.
            // A single large asset is retained rather than reread every frame.
            while (cache.Count > 1 && (cache.Count > EntryLimit || bytes > ByteLimit))
            {
                Mesh victim = null;
                long oldest = long.MaxValue;
                foreach (var pair in cache)
                {
                    if (ReferenceEquals(pair.Key, mesh) || pair.Value.Stamp >= oldest) continue;
                    oldest = pair.Value.Stamp;
                    victim = pair.Key;
                }
                if (ReferenceEquals(victim, null)) break;
                bytes -= cache[victim].Data.Bytes;
                cache.Remove(victim);
                Unlimited.DigTiming.Count("69.cacheEvict", 1);
            }
        }

        void ReportState()
        {
            Unlimited.DigTiming.StartupState("69.cacheEntries", cache.Count);
            Unlimited.DigTiming.StartupState("69.cacheBytes", (int)Math.Min(bytes, int.MaxValue));
            Unlimited.DigTiming.StartupState("69.pendingReads", pending.Count);
        }

        static Snapshot ReadData(Mesh.MeshData data)
        {
            var watch = Stopwatch.StartNew();
            int n = data.vertexCount;
            Vector3[] vertices;
            using (var buffer = new NativeArray<Vector3>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory))
            {
                data.GetVertices(buffer);
                vertices = buffer.ToArray();
            }

            var normals = Array.Empty<Vector3>();
            if (data.HasVertexAttribute(VertexAttribute.Normal))
            {
                using var buffer = new NativeArray<Vector3>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                data.GetNormals(buffer);
                normals = buffer.ToArray();
            }

            var uv = Array.Empty<Vector2>();
            if (data.HasVertexAttribute(VertexAttribute.TexCoord0))
            {
                using var buffer = new NativeArray<Vector2>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                data.GetUVs(0, buffer);
                uv = buffer.ToArray();
            }

            var submeshes = new int[data.subMeshCount][];
            for (int sub = 0; sub < submeshes.Length; sub++)
            {
                var descriptor = data.GetSubMesh(sub);
                if (descriptor.topology != MeshTopology.Triangles)
                    throw new NotSupportedException("Non-triangle module mesh");
                using var buffer = new NativeArray<int>(descriptor.indexCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                data.GetIndices(buffer, sub, true); // preserve baseVertex
                submeshes[sub] = buffer.ToArray();
            }

            var triangles = Flatten(submeshes);
            return new Snapshot(vertices, normals, uv, submeshes, triangles, (int)watch.ElapsedMilliseconds);
        }

        static int[] Flatten(int[][] submeshes)
        {
            if (submeshes.Length == 1) return submeshes[0];
            int count = 0;
            foreach (var sub in submeshes) count = checked(count + sub.Length);
            var flat = new int[count];
            int offset = 0;
            foreach (var sub in submeshes)
            {
                Array.Copy(sub, 0, flat, offset, sub.Length);
                offset += sub.Length;
            }
            return flat;
        }

        static Snapshot ReadLegacy(Mesh mesh)
        {
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var uv = mesh.uv;
            var submeshes = new int[mesh.subMeshCount][];
            for (int sub = 0; sub < submeshes.Length; sub++)
                submeshes[sub] = mesh.GetTriangles(sub);
            var triangles = submeshes.Length == 1 ? submeshes[0] : mesh.triangles;
            return new Snapshot(vertices, normals, uv, submeshes, triangles, 0);
        }

        internal void Release()
        {
            // World destruction only. Ensure every native view has been disposed.
            foreach (var task in pending.Values)
                try { task.GetAwaiter().GetResult(); }
                catch (Exception) { /* fault already observed */ }
            pending.Clear();
            cache.Clear();
            fallback.Clear();
            completed.Clear();
            bytes = 0;
        }
    }
}
