using UnityEngine;

namespace WBG.TechArt.Stress
{
    /// <summary>Overlay with the two mode buttons (F1 / F2) and an orbit camera toggle (F6).</summary>
    [DisallowMultipleComponent]
    public class StressControls : MonoBehaviour
    {
        public StressModeController controller;
        public Camera cam;

        [Header("Orbit camera")]
        public bool orbit;
        public Vector3 cityCenter = new Vector3(120f, 0f, 120f);
        public float orbitRadius = 90f;
        public float orbitHeight = 35f;
        public float lookHeight = 3f;
        public float orbitPeriod = 40f;

        float _time;

        void Update()
        {
            if (orbit) _time += Time.deltaTime;
        }

        void LateUpdate()
        {
            if (cam == null || !orbit) return;
            float a = _time / orbitPeriod * Mathf.PI * 2f;
            Vector3 pos = cityCenter + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * orbitRadius + Vector3.up * orbitHeight;
            Vector3 target = cityCenter + Vector3.up * lookHeight;
            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(target - pos));
        }

        void OnGUI()
        {
            if (controller == null) return;

            var e = Event.current;
            if (e.type == EventType.KeyDown)
            {
                switch (e.keyCode)
                {
                    case KeyCode.F1: controller.Apply(StressMode.PropertyBlock); break;
                    case KeyCode.F2: controller.Apply(StressMode.RSUV); break;
                    case KeyCode.F6: orbit = !orbit; break;
                }
            }

            GUILayout.BeginArea(new Rect(10, 10, 260, 140), GUI.skin.box);
            GUILayout.Label("Mode: " + controller.Mode);
            if (GUILayout.Button("F1  PropertyBlock")) controller.Apply(StressMode.PropertyBlock);
            if (GUILayout.Button("F2  RSUV")) controller.Apply(StressMode.RSUV);
            orbit = GUILayout.Toggle(orbit, "F6  Orbit camera");
            GUILayout.EndArea();
        }
    }
}
