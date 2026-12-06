using System.Collections.Generic;
using Sabizan.Core;
using UnityEngine;

namespace Sabizan
{
    public sealed class WorldView
    {
        public readonly GameObject Root = new GameObject("MVP World");
        public static Vector3 Unity(System.Numerics.Vector3 v) => new Vector3(v.X, v.Y, v.Z);
        public static Material Material(Color color, bool unlit = false)
        {
            var template = Resources.Load<Material>(unlit ? "MvpUnlit" : "MvpLit");
            if (template != null) return new Material(template) { color = color };
            var shader = Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            var material = new Material(shader) { color = color };
            return material;
        }
        readonly List<Material> materials = new List<Material>();
        Material Make(Color c) { var m = Material(c); materials.Add(m); return m; }
        public WorldView()
        {
            var earth = Make(new Color(.29f, .33f, .29f));
            var road = Make(new Color(.52f, .48f, .39f));
            var plaster = Make(new Color(.71f, .66f, .52f));
            var timber = Make(new Color(.18f, .115f, .08f));
            var tile = Make(new Color(.17f, .24f, .27f));
            var stone = Make(new Color(.32f, .37f, .36f));
            var inn = Make(new Color(.54f, .24f, .15f));
            var gold = Make(new Color(.94f, .64f, .25f));
            Box("Ground", new Vector3(0, -.5f, 0), new Vector3(74, 1, 74), earth);
            Box("Main street", new Vector3(0, .007f, 0), new Vector3(17, .01f, 71), road, false);
            Box("Cross street", new Vector3(0, .012f, 2), new Vector3(71, .01f, 8), road, false);
            foreach (var b in WorldMap.Boxes)
            {
                var center = Unity((b.Min + b.Max) / 2); var size = Unity(b.Max - b.Min);
                Box(b.Name, center, size, b.Style == 2 ? inn : b.Style == 1 ? stone : plaster);
                if (b.Name != "Machiya") continue;
                // Decorative surfaces never extend into the shared collision geometry.
                Box("Roof tiles", new Vector3(center.x, b.Max.Y + .005f, center.z), new Vector3(size.x, .01f, size.z), tile, false);
                for (int x = -1; x <= 1; x++)
                {
                    Box("Timber front", center + new Vector3(x * 3.9f, 0, -size.z / 2 - .012f), new Vector3(.16f, 3.2f, .015f), timber, false);
                    Box("Timber back", center + new Vector3(x * 3.9f, 0, size.z / 2 + .012f), new Vector3(.16f, 3.2f, .015f), timber, false);
                }
                Box("Lintel", center + new Vector3(0, .8f, -size.z / 2 - .02f), new Vector3(size.x, .14f, .02f), timber, false);
                Box("Door", center + new Vector3(0, -.6f, -size.z / 2 - .025f), new Vector3(1.3f, 1.9f, .02f), timber, false);
            }
            Box("Inn floor", new Vector3(0, .02f, 25), new Vector3(11.4f, .03f, 9.4f), gold, false);
            for (int x = -1; x <= 1; x++)
                Box("Inn curtain", new Vector3(x * 3, 2.8f, 20), new Vector3(2.8f, .9f, .05f), inn, false);
            Label("TEAHOUSE  /  10s REST", new Vector3(0, 4.5f, 20), .13f, gold.color);
            Label("CLIMBABLE ROOFS", new Vector3(-15, 4.3f, -5), .1f, Color.white);
            for (int x = -1; x <= 1; x += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                var pos = new Vector3(x * 8, 0, z * 16);
                Box("Lantern post", pos + Vector3.up * 1.2f, new Vector3(.15f, 2.4f, .15f), timber, false);
                Box("Lantern", pos + Vector3.up * 2.6f, new Vector3(.5f, .6f, .5f), gold, false);
            }
            RenderSettings.ambientLight = new Color(.62f, .67f, .7f);
            RenderSettings.fog = true; RenderSettings.fogColor = new Color(.55f, .66f, .7f);
            RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogStartDistance = 45; RenderSettings.fogEndDistance = 110;
            var sun = new GameObject("MVP Sun").AddComponent<Light>(); sun.transform.SetParent(Root.transform);
            sun.type = LightType.Directional; sun.intensity = 1.5f; sun.color = new Color(1, .88f, .7f);
            sun.shadows = LightShadows.Soft; sun.transform.rotation = Quaternion.Euler(48, -28, 0);
        }
        void Box(string name, Vector3 center, Vector3 size, Material material, bool collision = true)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name;
            go.transform.SetParent(Root.transform); go.transform.position = center; go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = material;
            if (!collision) Object.Destroy(go.GetComponent<Collider>());
            else go.layer = 8;
        }
        void Label(string text, Vector3 position, float size, Color color)
        {
            var label = new GameObject(text).AddComponent<TextMesh>(); label.transform.SetParent(Root.transform);
            label.text = text; label.characterSize = size; label.fontSize = 60;
            label.anchor = TextAnchor.MiddleCenter; label.color = color; label.transform.position = position;
            label.transform.rotation = Quaternion.identity;
        }
        public void Dispose()
        {
            Object.Destroy(Root);
            foreach (var material in materials) Object.Destroy(material);
        }
    }
}
