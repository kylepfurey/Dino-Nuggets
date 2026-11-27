using System;
using UnityEngine;

namespace DN
{
    [Serializable]
    public class BiomeMaterial
    {
        [SerializeField] Material terrainMaterial;
        [SerializeField] Material waterMaterial;
        [SerializeField] AudioClip terrainSfx;
        [SerializeField] AudioClip ambienceSfx;
        [SerializeField] AudioClip musicSfx;

        public Material TerrainMaterial => terrainMaterial;
        public Material WaterMaterial => waterMaterial;
        public AudioClip TerrainSfx => terrainSfx;
        public AudioClip AmbienceSfx => ambienceSfx;
        public AudioClip MusicSfx => musicSfx;
    }
}
