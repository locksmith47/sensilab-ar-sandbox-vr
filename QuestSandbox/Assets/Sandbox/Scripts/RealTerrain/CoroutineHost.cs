//
//  CoroutineHost.cs
//
//  This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).
//

using System.Collections;
using UnityEngine;

namespace ARSandbox.RealTerrain
{
    // Runs coroutines for static code.
    public class CoroutineHost : MonoBehaviour
    {
        private static CoroutineHost instance;
        public static Coroutine Run(IEnumerator routine)
        {
            if (instance == null)
            {
                var go = new GameObject("MapTiles Coroutines");
                go.hideFlags = HideFlags.HideInHierarchy;
                DontDestroyOnLoad(go);
                instance = go.AddComponent<CoroutineHost>();
            }
            return instance.StartCoroutine(routine);
        }
    }
}
