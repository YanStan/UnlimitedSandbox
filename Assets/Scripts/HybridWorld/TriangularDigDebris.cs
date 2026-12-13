using System.Collections.Generic;
using UnityEngine;

namespace Unlimited.HybridWorld {
    public sealed class TriangularDigDebris : MonoBehaviour {
        static TriangularDigDebris instance;
        sealed class Piece { public GameObject go; public Rigidbody body; public MeshRenderer renderer; public Collider collider; public float readyAt; public bool attracting; public float speed; public float flightStart; public Vector3 flightOrigin; public Vector3 originalScale; public SurfaceMaterial surface; }
        readonly List<Piece> pool = new List<Piece>();
        Mesh mesh;
        sealed class SurfaceMaterial { public Material source, copy; public int active; public float lastUsed; }
        readonly Dictionary<Material,SurfaceMaterial> surfaces=new Dictionary<Material,SurfaceMaterial>();
        readonly List<Material> expiredSurfaces=new List<Material>();
        SurfaceMaterial GetSurface(Material source) {
            if(surfaces.TryGetValue(source,out var entry) && entry.source==source) { entry.lastUsed=Time.unscaledTime; return entry; }
            var copy=new Material(source) {name="Dig debris - "+source.name};
            if(copy.HasProperty("_HybridHoleEnabled")) copy.SetFloat("_HybridHoleEnabled",0f);
            // A shallow hit on a transition mesh uses the surface blend; a deep hit
            // has already been resolved to the real rock material before mutation.
            copy.DisableKeyword("UNLIMITED_DENSITY_DEEP_ROCK");
            if(copy.HasProperty("_UnlimitedOreMode") && copy.GetFloat("_UnlimitedOreMode")==0f)copy.SetFloat("_UnlimitedOreMode",-1f);
            if(copy.HasProperty("_DensityRockEnabled")) copy.SetFloat("_DensityRockEnabled",0f);
            entry=new SurfaceMaterial{source=source,copy=copy,lastUsed=Time.unscaledTime}; surfaces[source]=entry; return entry;
        }
        void Release(Piece piece) {
            if(piece.surface!=null){piece.surface.active--;piece.surface=null;}
            piece.renderer.sharedMaterial=null;
        }
        void PruneSurfaces() {
            expiredSurfaces.Clear();
            foreach(var pair in surfaces) if(pair.Value.active==0 && (!pair.Value.source || Time.unscaledTime-pair.Value.lastUsed>10f)) expiredSurfaces.Add(pair.Key);
            foreach(Material key in expiredSurfaces){Destroy(surfaces[key].copy);surfaces.Remove(key);}
        }
        Transform target;
        CharacterController pickupController;
        bool loggedPickup;
        float pickupSpeed = 5f;
        float nextTargetSearch;
        public static void Emit(List<Vector3> points, Vector3 center, Material source, int count, float delay, float speed, Camera camera) {
            if (!source || points.Count == 0) return;
            if (!instance) instance = new GameObject("Triangular debris DirectPickup V6 pool").AddComponent<TriangularDigDebris>();
            instance.Spawn(points,center,source,count,delay,speed,camera);
        }
        void Spawn(List<Vector3> points, Vector3 center, Material source, int count, float delay, float speed, Camera camera) {

            pickupSpeed = Mathf.Max(0.1f, speed);
            bool mobile=Application.isMobilePlatform;
            int cap=mobile?60:200;
            count=Mathf.Min(points.Count, mobile?Mathf.Max(1,count/2):count);
            if (!mesh) {
                mesh=new Mesh { name="Triangular shard V2 (4 faces)" };
                // Closed irregular tetrahedron, with independent vertices for flat faces.
                var corners = new[] { new Vector3(.02f,.85f,.02f), new Vector3(-.52f,-.42f,-.15f), new Vector3(.52f,-.42f,-.15f), new Vector3(0f,-.32f,.25f) };
                var faces = new[] { 0,1,2, 0,2,3, 0,3,1, 1,3,2 };
                var vertices = new Vector3[12];
                var triangles = new int[12];
                for (int f=0; f<4; f++) {
                    int k=f*3;
                    Vector3 a=corners[faces[k]], b=corners[faces[k+1]], c=corners[faces[k+2]];
                    if (Vector3.Dot(Vector3.Cross(b-a,c-a),(a+b+c)/3f)<0f) { var temp=b; b=c; c=temp; }
                    vertices[k]=a; vertices[k+1]=b; vertices[k+2]=c;
                    triangles[k]=k; triangles[k+1]=k+1; triangles[k+2]=k+2;
                }
                mesh.vertices=vertices;
                mesh.triangles=triangles;
                mesh.RecalculateNormals(); mesh.RecalculateBounds();
                Debug.Log("[TriangularDebrisV2] Active: 4 triangular faces per shard");
            }
            var surface=GetSurface(source);
            var players=FindObjectsByType<CharacterController>(FindObjectsSortMode.None);
            if (camera) SetTarget(camera.transform);
            else FindTarget();
            for(int i=0;i<count;i++) {
                int index=Random.Range(i,points.Count); var pos=points[index]; points[index]=points[i]; points[i]=pos;
                Piece piece=null;
                foreach(var candidate in pool) if(!candidate.go.activeSelf) { piece=candidate; break; }
                if(piece==null) {
                    if(pool.Count>=cap) break;
                    var go=new GameObject("Triangular shard V2"); go.SetActive(false); go.transform.SetParent(transform,false);
                    go.layer=2; // Ignore Raycast
                    go.AddComponent<MeshFilter>().sharedMesh=mesh;
                    var renderer=go.AddComponent<MeshRenderer>();
                    var collider=go.AddComponent<MeshCollider>(); collider.sharedMesh=mesh; collider.convex=true;
                    var body=go.AddComponent<Rigidbody>(); body.mass=0.2f;
                    piece=new Piece {go=go,body=body,renderer=renderer,collider=collider}; pool.Add(piece);

                }
                Release(piece); piece.surface=surface; surface.active++;
                piece.renderer.sharedMaterial=surface.copy;
                float scale=Random.Range(.25f,.65f);
                piece.go.transform.SetPositionAndRotation(pos,Random.rotation);
                piece.go.transform.localScale=new Vector3(scale,scale*Random.Range(.65f,1.3f),scale*Random.Range(.7f,1.4f));
                piece.originalScale = piece.go.transform.localScale;
                piece.attracting = false;
                piece.speed = pickupSpeed;
                piece.go.SetActive(true);
                piece.body.isKinematic = false;
                piece.body.detectCollisions = true;
                piece.collider.enabled = true;
                foreach(var player in players) Physics.IgnoreCollision(piece.go.GetComponent<Collider>(),player,true);
                var direction=(pos-center).normalized;
                piece.body.linearVelocity=direction*Random.Range(1f,3f)+Vector3.up*Random.Range(1f,3f);
                piece.body.angularVelocity=Random.insideUnitSphere*6f;
                // Enforce the requested 0.85 s minimum even on existing serialized settings.
                piece.readyAt = Time.time + Mathf.Max(0.85f, delay);
            }
        }
        void SetTarget(Transform cameraTransform) {
            target = cameraTransform;
            pickupController = target ? target.GetComponentInParent<CharacterController>() : null;
        }
        void FindTarget() {
            foreach (var player in FindObjectsByType<global::PlayerController>(FindObjectsSortMode.None)) {
                if (!player.isActiveAndEnabled) continue;
                foreach (var camera in player.GetComponentsInChildren<Camera>()) {
                    if (camera.isActiveAndEnabled) { SetTarget(camera.transform); return; }
                }
            }
            if (Camera.main) SetTarget(Camera.main.transform);
        }
        float nextPrune;
        void Update() {
            if(Time.unscaledTime>=nextPrune){nextPrune=Time.unscaledTime+1f;PruneSurfaces();}
            if (!target || !target.gameObject.activeInHierarchy) {
                if (Time.time >= nextTargetSearch) { nextTargetSearch = Time.time + 0.5f; FindTarget(); }
                if (!target || !target.gameObject.activeInHierarchy) return;
            }
            // Aim directly at the player's body, rather than at eye height.
            Vector3 destination = pickupController
                ? pickupController.transform.TransformPoint(pickupController.center)
                : target.position - Vector3.up * 0.7f;
            foreach (var piece in pool) {
                if (!piece.go.activeSelf || Time.time < piece.readyAt) continue;
                Transform tr = piece.go.transform;
                float distance = Vector3.Distance(tr.position, destination);
                if (!piece.attracting) {
                    if (!loggedPickup) { loggedPickup = true; Debug.Log($"[DirectPickupV6] Direct pickup (no lift), delay >= 0.85 s, target={target.name}, distance={distance:F2} m"); }
                    piece.body.linearVelocity = Vector3.zero;
                    piece.body.angularVelocity = Vector3.zero;
                    piece.body.isKinematic = true;
                    piece.body.detectCollisions = false;
                    piece.collider.enabled = false;
                    piece.attracting = true;
                    piece.flightStart = Time.time;
                    piece.flightOrigin = tr.position;
                }
                float duration = Mathf.Clamp(6.25f / Mathf.Max(0.1f, piece.speed), 0.9f, 3f);
                float t = Mathf.Clamp01((Time.time - piece.flightStart) / duration);
                float progress = t * t;
                // No preliminary lift, arc, or gathering point: each shard follows its own direct path.
                tr.position = Vector3.Lerp(piece.flightOrigin, destination, progress);
                tr.Rotate(90f * Time.deltaTime, 140f * Time.deltaTime, 45f * Time.deltaTime, Space.Self);
                tr.localScale = piece.originalScale;
                if (t >= 1f) { piece.go.SetActive(false); Release(piece); }
            }
        }
        void OnDestroy() { if(mesh) Destroy(mesh); foreach(var entry in surfaces.Values) if(entry.copy) Destroy(entry.copy); surfaces.Clear(); if(instance==this) instance=null; }
    }
}
