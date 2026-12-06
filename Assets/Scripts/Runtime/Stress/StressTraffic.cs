using System;
using System.Collections.Generic;
using UnityEngine;

namespace WBG.TechArt.Stress
{
    /// <summary>
    /// Moves characters and vehicles along square loops around the city blocks.
    /// ONE Update for all agents; position = pure function of elapsed time, so every run is identical.
    /// </summary>
    [DisallowMultipleComponent]
    public class StressTraffic : MonoBehaviour
    {
        public enum Kind { Character, Vehicle }

        [Serializable]
        public struct Agent
        {
            public Transform transform;
            public Kind kind;
            public Vector2 center;        // loop center, world XZ
            public float half;            // half size of the square loop
            public float speed;           // m/s, negative = other direction
            public float startDistance;   // where on the loop it starts
            public float groundY;         // root height when standing on the ground
            [NonSerialized] public float distance;
        }

        public List<Agent> agents = new List<Agent>();
        public bool paused;
        [Range(0f, 4f)] public float speedScale = 1f;

        void OnEnable() => ResetState();

        void Update()
        {
            if (!paused) Tick(Time.deltaTime * speedScale);
        }

        /// <summary>Put every agent back at its start position (used before each benchmark sample).</summary>
        public void ResetState()
        {
            for (int i = 0; i < agents.Count; i++)
            {
                var a = agents[i];
                a.distance = a.startDistance;
                agents[i] = a;
                Place(a);
            }
        }

        public void Tick(float dt)
        {
            for (int i = 0; i < agents.Count; i++)
            {
                var a = agents[i];
                a.distance += a.speed * dt;
                agents[i] = a;
                Place(a);
            }
        }

        static void Place(in Agent a)
        {
            if (a.transform == null) return;

            // heading = direction towards a point slightly ahead (smooth turns in the corners)
            float look = a.kind == Kind.Vehicle ? 3f : 1f;
            Vector2 p = Along(a, a.distance);
            Vector2 q = Along(a, a.distance + (a.speed >= 0f ? look : -look));
            Vector2 h = q - p;

            // vehicles drive along their local +X (long axis of the prefab), characters face local +Z
            float yaw = a.kind == Kind.Vehicle ? Mathf.Atan2(-h.y, h.x) : Mathf.Atan2(h.x, h.y);

            float y = a.groundY;
            if (a.kind == Kind.Character) y += Mathf.Abs(Mathf.Sin(a.distance * 3f)) * 0.12f;   // walking bounce

            a.transform.SetPositionAndRotation(new Vector3(p.x, y, p.y), Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f));
        }

        // point on the square loop at distance s (counter-clockwise)
        static Vector2 Along(in Agent a, float s)
        {
            float side = 2f * a.half;
            s = Mathf.Repeat(s, 4f * side);
            int k = (int)(s / side);
            float u = s - k * side - a.half;   // -half .. +half along the current side

            Vector2 local;
            switch (k)
            {
                case 0: local = new Vector2(u, -a.half); break;
                case 1: local = new Vector2(a.half, u); break;
                case 2: local = new Vector2(-u, a.half); break;
                default: local = new Vector2(-a.half, -u); break;
            }
            return a.center + local;
        }
    }
}
