using System;
using System.Collections.Generic;
using MEC;
using PrimitiveFlags = AdminToys.PrimitiveFlags;
using InvisibleInteractableToy = AdminToys.InvisibleInteractableToy;
using LabApi.Features.Wrappers;
using UnityEngine;

namespace Qlz.Model
{
    internal sealed class DrinkMachineModel : IDisposable
    {
        private PrimitiveObjectToy? root;
        private readonly List<AdminToy> trim = new();
        private readonly List<(PrimitiveObjectToy Toy, Vector3 Start, Quaternion Rotation, Vector3 End, Quaternion EndRotation)> panels = new();
        private CoroutineHandle collapse;
        // 残骸与整机共用局部坐标，旋转过或缩放过的饮料机也会在原地散开。
        private static readonly Dictionary<string, (Vector3 End, Vector3 Angles)> WreckLayout = new()
        {
            ["left-shell"] = (new(-1.32f, .04f, .25f), new(0, 12, 90)),
            ["right-shell"] = (new(1.45f, .04f, -.25f), new(0, -18, -90)),
            ["rear-shell"] = (new(.1f, .04f, 1.26f), new(90, -7, 0)),
            ["top-shell"] = (new(-.45f, .09f, -.71f), new(0, 24, 0)),
            ["keyboard-console"] = (new(.46f, .08f, -1.16f), new(90, -30, 0)),
            ["coin-face"] = (new(1.05f, .07f, -.95f), new(90, 25, 0)),
            ["drip-tray"] = (new(-.76f, .06f, -1.52f), new(0, -24, 0)),
            ["bottom-shell"] = (new(0, .14f, 0), new(0, 8, 0)),
        };
        internal InteractableToy Target { get; private set; } = null!;
        internal bool IsDestroyed => root == null || root.IsDestroyed;
        internal Vector3 Position => root?.Position ?? Vector3.zero;
        internal Vector3 SpeakerPosition => root?.Transform.TransformPoint(DrinkMachineGeometry.SpeakerPosition) ?? Vector3.zero;
        internal int ToyCount => DrinkMachineGeometry.Parts.Count + DrinkMachineGeometry.Labels.Length + 2;

        internal static DrinkMachineModel Spawn(Vector3 position, Quaternion rotation, float legacyScale)
        {
            // Keep existing machine_scale: 10 configurations at the authored two-metre size.
            float scale = float.IsNaN(legacyScale) || float.IsInfinity(legacyScale) ? 1f : Mathf.Clamp(legacyScale / 10f, 0.1f, 5f);
            float nearest = float.PositiveInfinity;
            int invisible = LayerMask.NameToLayer("InvisibleCollider");
            foreach (var hit in Physics.RaycastAll(position + Vector3.up * 1.5f, Vector3.down, 4f,
                         PlayerRoles.FirstPersonControl.FpcStateProcessor.Mask, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= nearest || hit.normal.y < .7f || hit.collider.gameObject.layer == invisible ||
                    hit.collider.GetComponentInParent<ReferenceHub>() != null ||
                    hit.collider.GetComponentInParent<AdminToys.AdminToyBase>() != null ||
                    (hit.rigidbody != null && !hit.rigidbody.isKinematic)) continue;
                nearest = hit.distance;
                position.y = hit.point.y + .015f;
            }
            if (float.IsPositiveInfinity(nearest))
                throw new InvalidOperationException($"No supported floor at {position:F2}.");
            var model = new DrinkMachineModel();
            try
            {
                model.root = PrimitiveObjectToy.Create(position, rotation, Vector3.one * scale, networkSpawn: false);
                model.root.GameObject.name = "SCP294-CoffeeMachine";
                model.root.Flags = PrimitiveFlags.None;
                model.root.IsStatic = true;
                model.root.Spawn();
                foreach (DrinkMachineGeometry.Part part in DrinkMachineGeometry.Parts)
                {
                    PrimitiveObjectToy toy = PrimitiveObjectToy.Create(part.Position, Quaternion.Euler(part.Rotation), part.Scale, networkSpawn: false);
                    toy.Parent = model.root.Transform;
                    // Geometry stays on UnityEngine.PrimitiveType because the Unity authoring preview shares it; Cube and Cylinder keep their values in PrimitiveToyType.
                    toy.Type = (AdminToys.PrimitiveToyType)(int)part.Type;
                    toy.Color = part.Color;
                    toy.Flags = (part.Visible ? PrimitiveFlags.Visible : PrimitiveFlags.None) | (part.Collidable ? PrimitiveFlags.Collidable : PrimitiveFlags.None);
                    toy.IsStatic = true;
                    toy.Spawn();
                    if (WreckLayout.TryGetValue(part.Name, out var wreck))
                        model.panels.Add((toy, part.Position, Quaternion.Euler(part.Rotation), wreck.End, Quaternion.Euler(wreck.Angles)));
                    else model.trim.Add(toy);
                }
                foreach (DrinkMachineGeometry.Label label in DrinkMachineGeometry.Labels)
                {
                    TextToy text = TextToy.Create(label.Position, Quaternion.Euler(label.Rotation), Vector3.one * label.Scale, networkSpawn: false);
                    text.Parent = model.root.Transform;
                    text.DisplaySize = new Vector2(label.Units, 40f);
                    text.TextFormat = "<align=center><size=" + label.FontSize + ">" + label.Text + "</size></align>";
                    text.IsStatic = true;
                    text.Spawn();
                    model.trim.Add(text);
                }
                model.Target = InteractableToy.Create(DrinkMachineGeometry.InteractionPosition, Quaternion.identity,
                    DrinkMachineGeometry.InteractionSize, networkSpawn: false);
                model.Target.Parent = model.root.Transform;
                model.Target.Shape = InvisibleInteractableToy.ColliderShape.Box;
                model.Target.InteractionDuration = 0.5f;
                model.Target.IsLocked = false;
                model.Target.IsStatic = true;
                model.Target.Spawn();
                return model;
            }
            catch { model.Dispose(); throw; }
        }

        internal void Shatter()
        {
            Target.IsLocked = true;
            Target.Destroy();
            foreach (AdminToy toy in trim)
                if (!toy.IsDestroyed) toy.Destroy();
            trim.Clear();
            foreach (var panel in panels) panel.Toy.IsStatic = false;
            collapse = Timing.RunCoroutine(Collapse());
        }

        private IEnumerator<float> Collapse()
        {
            const float seconds = .65f;
            float start = Time.time;
            float t;
            do
            {
                t = Mathf.Clamp01((Time.time - start) / seconds);
                foreach (var panel in panels)
                {
                    var position = Vector3.Lerp(panel.Start, panel.End, t);
                    position.y += .45f * 4f * t * (1f - t);
                    panel.Toy.Transform.localPosition = position;
                    panel.Toy.Transform.localRotation = Quaternion.Slerp(panel.Rotation, panel.EndRotation, t);
                }
                yield return Timing.WaitForSeconds(.05f);
            } while (t < 1f);
            foreach (var panel in panels) panel.Toy.IsStatic = true;
        }

        public void Dispose()
        {
            if (collapse.IsRunning) Timing.KillCoroutines(collapse);
            // Native AdminToy destruction cascades to the replicated child hierarchy.
            if (root != null && !root.IsDestroyed)
            {
                // Unity defers destruction; a same-frame replacement must not raycast onto the old cabinet.
                foreach (Collider collider in root.GameObject.GetComponentsInChildren<Collider>()) collider.enabled = false;
                root.Destroy();
            }
            root = null;
        }
    }
}
