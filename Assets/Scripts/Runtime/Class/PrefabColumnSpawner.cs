using System.Collections.Generic;
using UnityEngine;

namespace WBG.TechArt
{
    /// <summary>
    /// Spawns <see cref="count"/> copies of a prefab in a grid (rows x columns), as children of this object.
    /// Play mode: spawns in Start. Edit mode: right-click the component > Spawn / Clear.
    /// </summary>
    public class PrefabColumnSpawner : MonoBehaviour
    {
        public GameObject prefab;
        [Min(1)] public int count = 100;
        [Tooltip("Objects per row. 10 with count 100 = 10 rows of 10.")]
        [Min(1)] public int columns = 10;
        [Tooltip("Offset between two objects in the same row (local space).")]
        public Vector3 columnSpacing = new Vector3(1.5f, 0f, 0f);
        [Tooltip("Offset between two rows (local space).")]
        public Vector3 rowSpacing = new Vector3(0f, 0f, 1.5f);
        public bool spawnOnStart = true;

        public readonly List<GameObject> spawned = new List<GameObject>();

        void Start()
        {
            if (spawnOnStart) Spawn();
        }

        [ContextMenu("Spawn")]
        public void Spawn()
        {
            if (prefab == null) { Debug.LogWarning("PrefabColumnSpawner: no prefab assigned.", this); return; }

            Clear();
            for (int i = 0; i < count; i++)
            {
                int column = i % columns;
                int row = i / columns;

                var go = Instantiate(prefab, transform);
                go.name = prefab.name + "_" + i;
                go.transform.localPosition = columnSpacing * column + rowSpacing * row;
                spawned.Add(go);
            }
        }

        [ContextMenu("Clear")]
        public void Clear()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(child); else DestroyImmediate(child);
            }
            spawned.Clear();
        }
    }
}
