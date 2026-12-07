using UnityEngine;

namespace ARSandbox
{
    public static class UIParenting
    {
        // Puts a newly instantiated UI item under a layout area. The old SetParent(parent) kept the item's world
        // pose, which matched on the flat screen canvas but not on the VR panel (rotated, out in the room): items
        // came in turned away from the user and off the panel's plane. This keeps the item flat on its parent and
        // leaves x/y to the layout group.
        public static void AttachTo(this Transform item, Transform parent)
        {
            item.SetParent(parent, false);
            item.localRotation = Quaternion.identity;
            item.localScale = Vector3.one;
            Vector3 p = item.localPosition;
            item.localPosition = new Vector3(p.x, p.y, 0f);
        }
    }
}
