// Vinyl - vinyl.dev

#if VINYL_NATIVE_FACE_TRACKING
using System;
using System.Collections.Generic;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace Vinyl.FaceTracking
{
    // Editor-only MonoBehaviours cannot be attached to avatars.
    // Install a callback after LateUpdate instead, without replacing any other emulator's player loop.
    internal sealed class NativeFaceTrackingUpdater : IDisposable
    {
        private readonly PlayerLoopSystem.UpdateFunction tick;
        private bool bIsDisposed;

        internal NativeFaceTrackingUpdater(Action callback)
        {
            tick = () => callback();
            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
            if (!TryModify(ref loop, true))
            {
                throw new InvalidOperationException("Could not find Unity's LateUpdate player loop.");
            }

            PlayerLoop.SetPlayerLoop(loop);
        }

        private bool TryModify(ref PlayerLoopSystem system, bool bAdd)
        {
            if (system.type == typeof(PreLateUpdate))
            {
                var children = new List<PlayerLoopSystem>(system.subSystemList ?? Array.Empty<PlayerLoopSystem>());
                if (bAdd)
                {
                    children.Add(new PlayerLoopSystem { type = typeof(NativeFaceTrackingUpdater), updateDelegate = tick });
                }
                else
                {
                    children.RemoveAll(child => child.type == typeof(NativeFaceTrackingUpdater) && child.updateDelegate == tick);
                }

                system.subSystemList = children.ToArray();
                return true;
            }
            if (system.subSystemList == null)
            {
                return false;
            }

            for (int i = 0; i < system.subSystemList.Length; i++)
            {
                if (TryModify(ref system.subSystemList[i], bAdd))
                {
                    return true;
                }
            }

            return false;
        }

        public void Dispose()
        {
            if (bIsDisposed)
            {
                return;
            }

            bIsDisposed = true;
            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
            if (TryModify(ref loop, false))
            {
                PlayerLoop.SetPlayerLoop(loop);
            }
        }
    }
}
#endif
