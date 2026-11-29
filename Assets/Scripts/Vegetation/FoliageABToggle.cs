using UnityEngine;
using UnityEngine.InputSystem;
namespace Unlimited.Vegetation {
public sealed class FoliageABToggle : MonoBehaviour {
 static readonly int QualityId=Shader.PropertyToID("_UnlimitedFoliageQuality");
 static readonly int HideId=Shader.PropertyToID("_UnlimitedHideFoliage");
 static readonly string[] Names={"Medium","Medium","High","Ultra"};
 int quality; float showUntil;
 [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
 static void Install(){var go=new GameObject("Foliage Quality");DontDestroyOnLoad(go);go.AddComponent<FoliageABToggle>();}
 void Awake(){quality=Mathf.Clamp(PlayerPrefs.GetInt("Unlimited.FoliageQuality",1),1,3);Apply();}
 void Apply(){Shader.SetGlobalFloat(HideId,0);Shader.SetGlobalFloat(QualityId,quality);showUntil=Time.unscaledTime+3;Debug.Log("[Foliage Quality] "+Names[quality]);}
 void Update(){if(Keyboard.current==null || !Keyboard.current.f10Key.wasPressedThisFrame)return;quality=quality>=3?1:quality+1;PlayerPrefs.SetInt("Unlimited.FoliageQuality",quality);PlayerPrefs.Save();Apply();}
 void OnGUI(){if(Time.unscaledTime<showUntil)GUI.Box(new Rect(12,12,220,35),"Foliage: "+Names[quality]);}
 void OnDestroy(){Shader.SetGlobalFloat(HideId,0);Shader.SetGlobalFloat(QualityId,3);}
}}
