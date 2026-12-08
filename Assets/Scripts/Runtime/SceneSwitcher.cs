using UnityEngine;
using UnityEngine.SceneManagement;

namespace WBG.TechArt
{
    [DisallowMultipleComponent]
    public class SceneSwitcher : MonoBehaviour
    {
        [System.Serializable]
        public struct Entry
        {
            public string label;
            public string sceneName;
        }

        public Entry[] scenes =
        {
            new Entry { label = "Part B", sceneName = "PART B" },
            new Entry { label = "Part C", sceneName = "PART C" },
            new Entry { label = "Part D", sceneName = "PART D" },
        };

        const float ButtonWidth = 80f;
        const float ButtonHeight = 28f;
        const float Margin = 10f;

        void OnGUI()
        {
            string current = SceneManager.GetActiveScene().name;
            float width = scenes.Length * ButtonWidth + (scenes.Length - 1) * 4f + 12f;

            GUILayout.BeginArea(new Rect(Screen.width - width - Margin, Margin, width, ButtonHeight + 12f), GUI.skin.box);
            GUILayout.BeginHorizontal();
            foreach (var s in scenes)
            {
                bool isCurrent = s.sceneName == current;
                GUI.enabled = !isCurrent;
                if (GUILayout.Button(s.label, GUILayout.Width(ButtonWidth), GUILayout.Height(ButtonHeight)))
                    SceneManager.LoadScene(s.sceneName);
                GUI.enabled = true;
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }
    }
}
