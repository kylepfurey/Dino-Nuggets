using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DN
{
    [CreateAssetMenu(fileName = "MaterialTable", menuName = "Scriptable Objects/Material Table")]
    public class MaterialTable : ScriptableObject
    {
        [SerializeField] Dictionary<string, BiomeMaterial> table;
        public BiomeMaterial Get(string id)
        {
            if (!table.TryGetValue(id.Trim().ToLower(), out var result))
                return table["default"];
            return result;
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            Dictionary<string, BiomeMaterial> table = new();
            foreach (var pair in this.table)
                table[pair.Key.Trim().ToLower()] = pair.Value;
            this.table = table;
            if (!this.table.ContainsKey("default"))
                this.table["default"] = null;
            EditorUtility.SetDirty(this);
        }
#endif
    }
}
