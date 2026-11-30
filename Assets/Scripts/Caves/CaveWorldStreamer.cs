using System.Collections.Generic;
using UnityEngine;
namespace Unlimited.Caves {
[DisallowMultipleComponent]
public sealed class CaveWorldStreamer : MonoBehaviour {
 public Transform player;
 [Min(1)] public float loadRadius=150, unloadRadius=200, colliderRadius=100;
 [Min(.01f)] public float updateInterval=.1f;
 [Min(1)] public int maxLoadsPerFrame=4;
 public bool diagnostics=true;
 sealed class Entry { public GameObject go; public Vector3 center; public Collider[] colliders; public bool[] original; public float distance; }
 readonly List<Entry> entries=new List<Entry>();
 readonly List<Entry> pending=new List<Entry>();
 float next, logAt; bool initialized;
 void Start(){foreach(Transform child in transform){if(!child.GetComponent<MeshFilter>() || child.GetComponentInChildren<Camera>(true) || child.GetComponentInChildren<CaveFlyCamera>(true) || (player && player.IsChildOf(child)))continue;var e=new Entry{go=child.gameObject,center=child.TransformPoint(Vector3.one*25),colliders=child.GetComponentsInChildren<Collider>(true)};e.original=new bool[e.colliders.Length];for(int i=0;i<e.colliders.Length;i++){e.original[i]=e.colliders[i].enabled;e.colliders[i].enabled=false;}entries.Add(e);e.go.SetActive(false);}initialized=true;}
 void Update(){if(!initialized)return;if(!player){var cam=Camera.main;if(!cam)cam=FindFirstObjectByType<Camera>();if(cam)player=cam.transform;else return;}
 if(Time.unscaledTime>=next){next=Time.unscaledTime+Mathf.Max(.01f,updateInterval);pending.Clear();float load=Mathf.Max(1,loadRadius),unload=Mathf.Max(load,unloadRadius);foreach(var e in entries){Vector3 d=player.position-e.center;d=new Vector3(Mathf.Max(0,Mathf.Abs(d.x)-25),Mathf.Max(0,Mathf.Abs(d.y)-25),Mathf.Max(0,Mathf.Abs(d.z)-25));e.distance=d.sqrMagnitude;if(e.go.activeSelf&&e.distance>unload*unload)e.go.SetActive(false);if(!e.go.activeSelf&&e.distance<=load*load)pending.Add(e);if(e.go.activeSelf)SetColliders(e);}pending.Sort((a,b)=>a.distance.CompareTo(b.distance));}
 int budget=Mathf.Max(1,maxLoadsPerFrame);while(budget-->0&&pending.Count>0){var e=pending[0];pending.RemoveAt(0);SetColliders(e);e.go.SetActive(true);}if(diagnostics&&Time.unscaledTime>=logAt){logAt=Time.unscaledTime+5;int active=0,collision=0;foreach(var e in entries)if(e.go.activeSelf){active++;foreach(var c in e.colliders)if(c.enabled)collision++;}Debug.Log($"[CaveStreaming] active {active}/{entries.Count}; colliders {collision}; pending {pending.Count}");}}
 void SetColliders(Entry e){bool near=e.distance<=colliderRadius*colliderRadius;for(int i=0;i<e.colliders.Length;i++)e.colliders[i].enabled=near&&e.original[i];}
}
}
