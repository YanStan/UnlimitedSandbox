using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
namespace Unlimited.Caves
{
    public sealed class CaveFlyCamera : MonoBehaviour
    {
        public float speed = 8f;
        public float sensitivity = .15f;
        float yaw, pitch;
        public static readonly Vector3 SpawnPosition = new Vector3(80f,35f,80f);
        public static Quaternion SpawnRotation => Quaternion.LookRotation(new Vector3(25f,25f,25f)-SpawnPosition);
        void Start(){ResetPose(); Debug.Log($"[CaveFlyCamera] Active. Spawn position: {transform.position}");}
        public void ResetPose(){transform.SetPositionAndRotation(SpawnPosition,SpawnRotation);yaw=transform.eulerAngles.y;pitch=Mathf.DeltaAngle(0,transform.eulerAngles.x);}
        void OnEnable(){yaw=transform.eulerAngles.y; pitch=Mathf.DeltaAngle(0,transform.eulerAngles.x);}
        void OnDisable(){Cursor.lockState=CursorLockMode.None; Cursor.visible=true;}
        void Update(){
            Vector2 delta=Vector2.zero; Vector3 move=Vector3.zero; bool look=false, fast=false;
#if ENABLE_INPUT_SYSTEM
            var k=Keyboard.current; var m=Mouse.current;
            if(k!=null){move=new Vector3((k.dKey.isPressed?1:0)-(k.aKey.isPressed?1:0),(k.eKey.isPressed?1:0)-(k.qKey.isPressed?1:0),(k.wKey.isPressed?1:0)-(k.sKey.isPressed?1:0));fast=k.leftShiftKey.isPressed;}
            if(m!=null){look=m.rightButton.isPressed;delta=m.delta.ReadValue();}
#elif ENABLE_LEGACY_INPUT_MANAGER
            move=new Vector3(Input.GetAxisRaw("Horizontal"),(Input.GetKey(KeyCode.E)?1:0)-(Input.GetKey(KeyCode.Q)?1:0),Input.GetAxisRaw("Vertical"));fast=Input.GetKey(KeyCode.LeftShift);look=Input.GetMouseButton(1);delta=new Vector2(Input.GetAxisRaw("Mouse X"),Input.GetAxisRaw("Mouse Y"))*10;
#endif
            if(look){yaw+=delta.x*sensitivity;pitch=Mathf.Clamp(pitch-delta.y*sensitivity,-89,89);transform.rotation=Quaternion.Euler(pitch,yaw,0);}
            transform.position+=(transform.right*move.x+Vector3.up*move.y+transform.forward*move.z).normalized*speed*(fast?3:1)*Time.unscaledDeltaTime;
        }
    }
}
