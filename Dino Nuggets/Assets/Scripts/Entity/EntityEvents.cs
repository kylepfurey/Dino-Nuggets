using UnityEngine;

namespace DN
{
    public class EntityEvents : MonoBehaviour
    {
        Entity entity;
        [SerializeField] Animator animator;

        void Awake() => entity = transform.parent.GetComponent<Entity>();

        public void OnFootstep(Object foot)
        {
            Transform pivot = foot as Transform;
            if (entity.Sfx.FootstepSfx != null)
                entity.Sfx.FootstepSfx.SpawnSound(pivot != null ? pivot : entity.transform);
            else
                WorldGenerator.Instance.GetBiome(transform.position).BiomeMaterial.TerrainSfx.SpawnSound(pivot != null ? pivot : entity.transform);
        }
    }
}
