using System.Collections.Generic;
using UnityEngine;

namespace WBG.TechArt.Stress
{
    /// <summary>
    /// Two ways to give every object its own colour:
    ///   PropertyBlock : colour in a MaterialPropertyBlock per renderer, drawn with a shader that declares
    ///                   the colour per-instance (GPU instancing). One shared material for everybody.
    ///   RSUV          : colour in the renderer user value, on the original shared materials (S_Main),
    ///                   drawn by the GPU Resident Drawer.
    /// Each mode uses the shader that suits it, so the comparison is fair.
    /// </summary>
    public enum StressMode { PropertyBlock, RSUV }

    [DisallowMultipleComponent]
    public class StressModeController : MonoBehaviour
    {
        enum Category { Props, Buildings, Characters, Vehicles }

        [Header("City roots (each child = one object)")]
        public Transform props;
        public Transform buildings;
        public Transform characters;
        public Transform vehicles;

        [Header("PropertyBlock mode")]
        [Tooltip("Material whose shader declares _BaseColor per-instance (WBG/Test/MPB Per Instance), GPU instancing enabled. " +
                 "Used in PropertyBlock mode only: RSUV mode puts the original materials back.")]
        public Material propertyBlockMaterial;

        public StressMode startMode = StressMode.RSUV;
        public StressMode Mode { get; private set; }

        class Entry
        {
            public Renderer renderer;
            public Color color;
            public Material[] original;   // restored in RSUV mode
        }

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int RTint = Shader.PropertyToID("_R_Tint");
        static readonly int GTint = Shader.PropertyToID("_G_Tint");
        static readonly int BTint = Shader.PropertyToID("_B_Tint");

        readonly List<Entry> _entries = new List<Entry>();
        MaterialPropertyBlock _block;
        Material[] _single;

        void Awake()
        {
            _block = new MaterialPropertyBlock();
            Collect();
        }

        void Start() => Apply(startMode);

        void Collect()
        {
            if (_entries.Count > 0) return;
            Collect(props, Category.Props);
            Collect(buildings, Category.Buildings);
            Collect(characters, Category.Characters);
            Collect(vehicles, Category.Vehicles);
        }

        void Collect(Transform root, Category cat)
        {
            if (root == null) return;
            for (int i = 0; i < root.childCount; i++)
            {
                Color c = ColorFor(cat, i);
                foreach (var r in root.GetChild(i).GetComponentsInChildren<Renderer>(true))
                {
                    bool wheel = cat == Category.Vehicles && r.transform.parent != null && r.transform.parent.name == "Wheels";
                    _entries.Add(new Entry
                    {
                        renderer = r,
                        color = wheel ? new Color(0.08f, 0.08f, 0.08f) : c,
                        original = r.sharedMaterials
                    });
                }
            }
        }

        // deterministic colours: the same object has the same colour in every mode
        static Color ColorFor(Category cat, int index)
        {
            float h = Mathf.Repeat(index * 0.61803398f, 1f);
            float a = Mathf.Repeat(index * 0.37f, 1f);
            float b = Mathf.Repeat(index * 0.73f, 1f);
            switch (cat)
            {
                case Category.Buildings: return Color.HSVToRGB(Mathf.Lerp(0.55f, 0.65f, h), Mathf.Lerp(0.05f, 0.30f, a), Mathf.Lerp(0.5f, 0.9f, b));
                case Category.Props: return Color.HSVToRGB(Mathf.Lerp(0.05f, 0.35f, h), 0.55f, Mathf.Lerp(0.55f, 0.85f, b));
                case Category.Characters: return Color.HSVToRGB(h, 0.7f, 0.95f);
                default: return Color.HSVToRGB(h, 0.85f, 0.9f);
            }
        }

        /// <summary>The material PropertyBlock mode draws with. Falls back to a runtime copy if none is assigned.</summary>
        Material PropertyBlockMaterial()
        {
            if (propertyBlockMaterial == null)
            {
                var shader = Shader.Find("WBG/Test/MPB Per Instance");
                if (shader != null)
                    propertyBlockMaterial = new Material(shader) { name = "MPB_PerInstance (runtime)", enableInstancing = true };
            }
            return propertyBlockMaterial;
        }

        public void Apply(StressMode mode)
        {
            if (!Application.isPlaying) return;   // modes modify the scene objects: play mode only
            Collect();
            if (_block == null) _block = new MaterialPropertyBlock();

            Material mpbMaterial = mode == StressMode.PropertyBlock ? PropertyBlockMaterial() : null;
            if (mpbMaterial != null && (_single == null || _single[0] != mpbMaterial)) _single = new[] { mpbMaterial };

            foreach (var e in _entries)
            {
                var r = e.renderer;
                if (r == null) continue;

                r.SetPropertyBlock(null);
                RSUV.Set(r, 0u);

                if (mode == StressMode.PropertyBlock)
                {
                    // One shared material with the per-instance colour, so GPU instancing can group the renderers.
                    if (mpbMaterial != null) r.sharedMaterials = _single;

                    _block.Clear();
                    _block.SetColor(BaseColor, e.color);
                    _block.SetColor(RTint, e.color);
                    _block.SetColor(GTint, e.color);
                    _block.SetColor(BTint, e.color);
                    r.SetPropertyBlock(_block);
                }
                else
                {
                    // Back to the original shared materials (S_Main).
                    r.sharedMaterials = e.original;

                    // S_Main layout: colour 3x4 bits, damage 6 (1 = intact), dissolve 6 (1 = visible), highlight 1, flash 7.
                    // The colour is written in linear (the graph reads it without sRGB conversion).
                    RSUV.Set(r, RSUV.Begin().Color(e.color.linear, 4).Norm(1f, 6).Norm(1f, 6).Bool(false).Norm(0f, 7));
                }
            }

            Mode = mode;
        }
    }
}
