using System;
using System.Collections.Generic;
using System.Reflection;
using MEC;
using Mirror;
using PrimitiveFlags = AdminToys.PrimitiveFlags;
using InvisibleInteractableToy = AdminToys.InvisibleInteractableToy;
using LabApi.Features.Wrappers;
using UnityEngine;

namespace Qlz.Model
{
    internal sealed class DrinkMachineModel : IDisposable
    {
        private const int PrimitivesPerStreamTick = 12;
        private const float StreamTickSeconds = 0.05f;
        private const float DetailRadius = 120f;
        private static readonly Action<NetworkIdentity, NetworkConnectionToClient> Show =
            (Action<NetworkIdentity, NetworkConnectionToClient>)(typeof(NetworkIdentity)
                .GetMethod("AddObserver", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException("Mirror.NetworkIdentity.AddObserver"))
                .CreateDelegate(typeof(Action<NetworkIdentity, NetworkConnectionToClient>));
        private PrimitiveObjectToy? root;
        private readonly List<AdminToy> trim = new();
        private int firstDetail;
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
            if (Physics.Raycast(position + Vector3.up * 2f, Vector3.down, out RaycastHit floor, 12f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) position.y = floor.point.y + 0.015f;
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

                model.firstDetail = model.trim.Count;
                model.stream = Timing.RunCoroutine(model.StreamDetails(deferredParts, onReady));
                return model;
            }
            catch { model.Dispose(); throw; }
        }

        private void SpawnPart(DrinkMachineGeometry.Part part, bool detail = false)
        {
            PrimitiveObjectToy toy = PrimitiveObjectToy.Create(part.Position, Quaternion.Euler(part.Rotation), part.Scale, root!.Transform, false);
            toy.Type = part.Type;
            toy.Color = part.Color;
            toy.Flags = (part.Visible ? PrimitiveFlags.Visible : PrimitiveFlags.None) | (part.Collidable ? PrimitiveFlags.Collidable : PrimitiveFlags.None);
            toy.IsStatic = true;
            if (detail) toy.Base.netIdentity.visible = Visibility.ForceHidden;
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
                    SpawnPart(deferredParts[index], detail: true);
                DeliverDetails();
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
                text.Base.netIdentity.visible = Visibility.ForceHidden;
                text.Spawn();
                trim.Add(text);
                DeliverDetails();
            }

            if (!disposed && !shattered && !IsDestroyed)
                onReady?.Invoke();

            while (!disposed && !shattered && !IsDestroyed)
                yield return Timing.WaitForSeconds(DeliverDetails() ? StreamTickSeconds : .25f);
        }

        // Trim is static and always delivered in list order. Mirror already tracks each connection's
        // prefix, including disconnect cleanup. Keep delivered scenery to avoid another load on return.
        private bool DeliverDetails()
        {
            if (firstDetail == trim.Count) return false;
            bool more = false;
            foreach (Player viewer in Player.ReadyList)
            {
                if (viewer.ConnectionToClient is not { isReady: true } connection ||
                    Observes(trim[trim.Count - 1], connection) || !Observes(root!, connection) ||
                    // A fresh role can pass through its default spawn before being placed underground.
                    !CabinetAudio.InRange(viewer, Position, DetailRadius, minRoleAge: .75f)) continue;

                int start = firstDetail, end = trim.Count;
                while (start < end)
                {
                    int mid = (start + end) / 2;
                    if (Observes(trim[mid], connection)) start = mid + 1;
                    else end = mid;
                }

                int limit = Math.Min(trim.Count, start + PrimitivesPerStreamTick);
                int next = start;
                while (next < limit)
                {
                    AdminToy part = trim[next];
                    if (part is TextToy && next != start) break;
                    Show(part.Base.netIdentity, connection);
                    next++;
                    if (part is TextToy) break;
                }
                more |= next < trim.Count;
            }
            return more;
        }

        private static bool Observes(AdminToy toy, NetworkConnectionToClient connection) =>
            toy.Base.netIdentity.observers.TryGetValue(connection.connectionId, out var current) && current == connection;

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
