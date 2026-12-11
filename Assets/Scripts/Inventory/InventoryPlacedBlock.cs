using UnityEngine;
namespace Unlimited.Items
{
    // The independent one-metre grid block owns a material and an inventory item,
    // not the terrain density. It can be placed next to any existing grid face.
    [DisallowMultipleComponent]
    public sealed class InventoryPlacedBlock : MonoBehaviour
    {
        public Vector3Int Cell { get; internal set; }
        public ItemId Item { get; internal set; }
    }
}
