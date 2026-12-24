using SariaMod.Items.Strange;
using Terraria;

namespace SariaMod.Items.zTalking
{
    /// <summary>What a screen of dialogue can make Saria do (DialogueNode.ActionOnEnter).</summary>
    internal static class SariaDialogueActions
    {
        internal const string RoamHere = "saria:roam", FollowMe = "saria:follow", StandGuard = "saria:guard";

        internal static void Run(string action, Projectile projectile)
        {
            if (string.IsNullOrEmpty(action) || projectile?.active != true || projectile.ModProjectile is not Saria saria) return;
            switch (action)
            {
                case RoamHere: saria.SetRoamOrder(SariaRoamOrder.OnHerOwn); break;
                case FollowMe: saria.SetRoamOrder(SariaRoamOrder.Off); break;
                case StandGuard: saria.SetRoamOrder(SariaRoamOrder.Guard); break;
            }
        }
    }
}
