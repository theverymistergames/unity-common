using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using MisterGames.Actors;
using MisterGames.Actors.Actions;
using MisterGames.Character.Motion;
using MisterGames.Character.View;
using MisterGames.Common.Lists;
using UnityEngine;

namespace MisterGames.ActionLib.Character {

    [Serializable]
    public sealed class CharacterActionTeleportToRandomPoint : IActorAction {

        public bool preserveVelocity;
        public bool alignViewToPoint;
        public Transform[] points;

        public UniTask Apply(IActor context, CancellationToken cancellationToken = default) {
            if (points.Length == 0) return default;

            var point = points.GetRandom();

            point.GetPositionAndRotation(out var pos, out var rot);
            context.GetComponent<CharacterMotionPipeline>().Teleport(pos, rot, preserveVelocity);

            if (alignViewToPoint) {
                var view = context.GetComponent<CharacterViewPipeline>();
                var up = view.BodyUp;
                var forward = rot * Vector3.forward;

                view.BodyRotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(forward, up), up);
                view.HeadRotation = Quaternion.LookRotation(forward, up);
            }

            return default;
        }
    }

}
