using System;
using System.Collections.Generic;
using System.Linq;
using CustomPlayerEffects;
using MEC;
using PrimitiveFlags = AdminToys.PrimitiveFlags;
using InvisibleInteractableToy = AdminToys.InvisibleInteractableToy;
using LabApi.Features.Wrappers;
using PlayerRoles.FirstPersonControl;
using UnityEngine;
using Logger = LabApi.Features.Console.Logger;

namespace Qlz.Model
{
    internal sealed class DrinkMachineModel : IDisposable
    {
        private const int PrimitivesPerStreamTick = 12;
        private const float StreamTickSeconds = 0.05f;
        // The player capsule with its skin, and how far behind the cabinet the middle of a pushed-out body ends up (0.42 m).
        private const float BodyWidth = 0.84f;
        private const float PushedOut = 0.5f;
        private PrimitiveObjectToy? root;
        private readonly List<AdminToy> trim = new();
        private readonly List<(PrimitiveObjectToy Toy, Vector3 Start, Quaternion Rotation, Vector3 End, Quaternion EndRotation)> panels = new();
        private CoroutineHandle stream;
        private CoroutineHandle collapse;
        private bool shattered;
        private bool disposed;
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

        internal static DrinkMachineModel Spawn(Vector3 position, Quaternion rotation, float legacyScale, Action? onReady = null)
        {
            // Keep existing machine_scale: 10 configurations at the authored two-metre size.
            float scale = float.IsNaN(legacyScale) || float.IsInfinity(legacyScale) ? 1f : Mathf.Clamp(legacyScale / 10f, 0.1f, 5f);
            // The floor, not the head of a player standing there.
            foreach (RaycastHit floor in Physics.RaycastAll(position + Vector3.up * 2f, Vector3.down, 12f,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).OrderBy(hit => hit.distance))
            {
                if (floor.collider.GetComponentInParent<ReferenceHub>() != null) continue;
                position.y = floor.point.y + 0.015f;
                break;
            }
            var model = new DrinkMachineModel();
            try
            {
                model.root = PrimitiveObjectToy.Create(position, rotation, Vector3.one * scale, networkSpawn: false);
                model.root.GameObject.name = "SCP294-CoffeeMachine";
                model.root.Flags = PrimitiveFlags.None;
                model.root.IsStatic = true;
                model.root.Spawn();

                // Spawn collision, core shell panels (also used by Shatter), and the interaction target immediately.
                // Remaining trim primitives and TextToy canvases stream gradually so clients never stall on a single frame.
                var deferredParts = new List<DrinkMachineGeometry.Part>(DrinkMachineGeometry.Parts.Count);
                foreach (DrinkMachineGeometry.Part part in DrinkMachineGeometry.Parts)
                {
                    if (part.Collidable || WreckLayout.ContainsKey(part.Name))
                        model.SpawnPart(part);
                    else
                        deferredParts.Add(part);
                }

                model.Target = InteractableToy.Create(DrinkMachineGeometry.InteractionPosition, Quaternion.identity,
                    DrinkMachineGeometry.InteractionSize, model.root.Transform, false);
                model.Target.Shape = InvisibleInteractableToy.ColliderShape.Box;
                model.Target.InteractionDuration = 0.5f;
                model.Target.IsLocked = false;
                model.Target.IsStatic = true;
                model.Target.Spawn();

                model.stream = Timing.RunCoroutine(model.StreamDetails(deferredParts, onReady));
                return model;
            }
            catch { model.Dispose(); throw; }
        }

        /// <summary>
        /// Crushes whoever stands where the cabinet is, the way the native Chaos car kills a player it runs into
        /// (<c>PitKiller.OnTriggerEnter</c>). A body that only touches the cabinet is pushed clear and lives.
        /// </summary>
        /// <returns>True while a living player is still caught there: one just crushed, or one the native rules spare for now
        /// (spawn protection, god mode, noclip).</returns>
        internal bool CrushInside()
        {
            if (shattered || IsDestroyed) return false;
            DrinkMachineGeometry.Part solid = DrinkMachineGeometry.Parts.First(part => part.Collidable);
            float scale = root!.Scale.x;
            Vector3 centre = solid.Position * scale, size = solid.Scale * scale;
            // With a wall closer behind the cabinet than a body is wide, the game pushes whoever was caught into that wall.
            Vector3 back = root.Rotation * Vector3.forward;
            if (Physics.RaycastAll(root.Position + root.Rotation * centre, back, size.z * .5f + BodyWidth, FpcStateProcessor.Mask,
                    QueryTriggerInteraction.Ignore).Any(hit => hit.collider.GetComponentInParent<ReferenceHub>() == null &&
                                                               hit.collider.GetComponentInParent<AdminToys.AdminToyBase>() == null))
            {
                size.z += PushedOut;
                centre.z += PushedOut * .5f;
            }

            bool occupied = false;
            Quaternion toLocal = Quaternion.Inverse(root.Rotation);
            foreach (Player player in Player.List)
            {
                if (player.IsHost || player.RoleBase is not IFpcRole fpc) continue;
                CharacterController body = fpc.FpcModule.CharController;
                Transform scaled = body.transform;
                Vector3 local = toLocal * (scaled.TransformPoint(body.center) - root.Position) - centre;
                if (Mathf.Abs(local.x) > size.x * .5f || Mathf.Abs(local.z) > size.z * .5f ||
                    Mathf.Abs(local.y) >= (size.y + body.height * scaled.lossyScale.y) * .5f) continue;
                occupied = true;

                ReferenceHub hub = player.ReferenceHub;
                // The effect would wait out spawn protection and then kill the player wherever they had gone.
                if (!PitDeath.ValidatePlayer(hub) || hub.playerEffectsController.GetEffect<SpawnProtected>().IsEnabled) continue;
                PitDeath effect = hub.playerEffectsController.GetEffect<PitDeath>();
                if (effect.IsEnabled) continue;
                effect.IsEnabled = true;
                Logger.Info($"[SCP-294?] {player.Nickname} stood where the cabinet appeared: crushed.");
            }
            return occupied;
        }

        private void SpawnPart(DrinkMachineGeometry.Part part)
        {
            PrimitiveObjectToy toy = PrimitiveObjectToy.Create(part.Position, Quaternion.Euler(part.Rotation), part.Scale, root!.Transform, false);
            toy.Type = part.Type;
            toy.Color = part.Color;
            toy.Flags = (part.Visible ? PrimitiveFlags.Visible : PrimitiveFlags.None) | (part.Collidable ? PrimitiveFlags.Collidable : PrimitiveFlags.None);
            toy.IsStatic = true;
            toy.Spawn();
            if (WreckLayout.TryGetValue(part.Name, out var wreck))
                panels.Add((toy, part.Position, Quaternion.Euler(part.Rotation), wreck.End, Quaternion.Euler(wreck.Angles)));
            else
                trim.Add(toy);
        }

        private IEnumerator<float> StreamDetails(List<DrinkMachineGeometry.Part> deferredParts, Action? onReady)
        {
            int index = 0;
            while (index < deferredParts.Count)
            {
                yield return Timing.WaitForSeconds(StreamTickSeconds);
                if (disposed || shattered || IsDestroyed) yield break;
                int end = Math.Min(index + PrimitivesPerStreamTick, deferredParts.Count);
                for (; index < end; index++)
                    SpawnPart(deferredParts[index]);
            }

            // Spawn one TextToy canvas per tick so low-FPS clients never rebuild multiple world-space TMP canvases in one frame.
            foreach (DrinkMachineGeometry.Label label in DrinkMachineGeometry.Labels)
            {
                yield return Timing.WaitForSeconds(StreamTickSeconds);
                if (disposed || shattered || IsDestroyed) yield break;
                TextToy text = TextToy.Create(label.Position, Quaternion.Euler(label.Rotation), Vector3.one * label.Scale, root!.Transform, false);
                text.DisplaySize = new Vector2(label.Units, 40f);
                text.TextFormat = "<align=center><size=" + label.FontSize + ">" + label.Text + "</size></align>";
                text.IsStatic = true;
                text.Spawn();
                trim.Add(text);
            }

            if (!disposed && !shattered && !IsDestroyed)
                onReady?.Invoke();
        }

        internal void Shatter()
        {
            if (shattered || disposed) return;
            shattered = true;
            if (stream.IsRunning) Timing.KillCoroutines(stream);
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
            disposed = true;
            if (stream.IsRunning) Timing.KillCoroutines(stream);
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
