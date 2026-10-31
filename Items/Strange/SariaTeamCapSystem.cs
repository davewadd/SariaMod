using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed class SariaTeamCapSystem : ModSystem
    {
        public const int MaxSariasPerTeam = 2;

        private readonly int[] admittedSariaIdentity = new int[Main.maxPlayers];
        private readonly int[] admittedTeam = new int[Main.maxPlayers];
        private readonly int[] selectedSariaIndex = new int[Main.maxPlayers];
        private readonly bool[] activeSariaOwner = new bool[Main.maxPlayers];
        private readonly bool[] incomingSariaOwner = new bool[Main.maxPlayers];
        private readonly bool[] rejectedSariaOwner = new bool[Main.maxPlayers];
        private bool trackingInitialized;

        public override void OnWorldLoad()
        {
            ResetTracking();
        }

        public override void OnWorldUnload()
        {
            ResetTracking();
        }

        public override void PostUpdateProjectiles()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                return;
            }

            Array.Fill(selectedSariaIndex, -1);
            Array.Clear(activeSariaOwner, 0, activeSariaOwner.Length);
            Array.Clear(incomingSariaOwner, 0, incomingSariaOwner.Length);
            Array.Clear(rejectedSariaOwner, 0, rejectedSariaOwner.Length);

            SelectSariaForEachActiveOwner();
            if (!trackingInitialized)
            {
                AdmitCurrentSariasAsBaseline();
                RejectAdditionalSariasForAdmittedOwners();
                trackingInitialized = true;
                return;
            }

            RejectAdditionalSariasForAdmittedOwners();
            ClassifyIncomingSarias();
            RejectIncomingSariasBeyondTeamCapacity();
            ApplyAdmissions();
        }

        private void SelectSariaForEachActiveOwner()
        {
            int sariaType = ModContent.ProjectileType<Saria>();
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                // Testing Staff test Sarias are never admitted, counted or rejected.
                if (!projectile.active || projectile.type != sariaType
                    || projectile.owner < 0 || projectile.owner >= Main.maxPlayers
                    || Saria.IsTest(projectile))
                {
                    continue;
                }

                int owner = projectile.owner;
                if (!Main.player[owner].active)
                {
                    continue;
                }

                int selectedIndex = selectedSariaIndex[owner];
                if (selectedIndex < 0 || projectile.identity == admittedSariaIdentity[owner])
                {
                    selectedSariaIndex[owner] = i;
                }
            }
        }

        private void AdmitCurrentSariasAsBaseline()
        {
            for (int owner = 0; owner < Main.maxPlayers; owner++)
            {
                Player player = Main.player[owner];
                int projectileIndex = selectedSariaIndex[owner];
                if (!player.active || projectileIndex < 0)
                {
                    admittedSariaIdentity[owner] = -1;
                    admittedTeam[owner] = player.active ? player.team : -1;
                    continue;
                }

                int occupiedSlots = 0;
                // The first server tick has no prior admission history, so
                // player index is the deterministic tie-breaker for each group.
                for (int otherOwner = 0; otherOwner < owner; otherOwner++)
                {
                    if (admittedSariaIdentity[otherOwner] >= 0
                        && admittedTeam[otherOwner] == player.team)
                    {
                        occupiedSlots++;
                    }
                }

                if (occupiedSlots >= MaxSariasPerTeam)
                {
                    KillOwnedSarias(owner);
                    admittedSariaIdentity[owner] = -1;
                    admittedTeam[owner] = player.team;
                    continue;
                }

                admittedSariaIdentity[owner] = Main.projectile[projectileIndex].identity;
                admittedTeam[owner] = player.team;
            }
        }

        private void RejectAdditionalSariasForAdmittedOwners()
        {
            int sariaType = ModContent.ProjectileType<Saria>();
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                // Testing Staff test Sarias are never admitted, counted or rejected.
                if (!projectile.active || projectile.type != sariaType
                    || projectile.owner < 0 || projectile.owner >= Main.maxPlayers
                    || Saria.IsTest(projectile))
                {
                    continue;
                }

                int owner = projectile.owner;
                int admittedIdentity = admittedSariaIdentity[owner];
                int selectedIndex = selectedSariaIndex[owner];
                if (admittedIdentity < 0 || selectedIndex < 0
                    || Main.projectile[selectedIndex].identity != admittedIdentity)
                {
                    continue;
                }

                if (projectile.identity != admittedIdentity)
                {
                    projectile.Kill();
                }
            }
        }

        private void ClassifyIncomingSarias()
        {
            for (int owner = 0; owner < Main.maxPlayers; owner++)
            {
                Player player = Main.player[owner];
                int projectileIndex = selectedSariaIndex[owner];
                if (!player.active || projectileIndex < 0)
                {
                    admittedSariaIdentity[owner] = -1;
                    admittedTeam[owner] = player.active ? player.team : -1;
                    continue;
                }

                Projectile saria = Main.projectile[projectileIndex];
                activeSariaOwner[owner] = true;
                // A new projectile and an existing Saria entering a different team are both
                // incoming. Either may be rejected, but an unchanged incumbent never is.
                incomingSariaOwner[owner] = admittedSariaIdentity[owner] != saria.identity
                    || admittedTeam[owner] != player.team;
            }
        }

        private void RejectIncomingSariasBeyondTeamCapacity()
        {
            for (int owner = 0; owner < Main.maxPlayers; owner++)
            {
                if (!incomingSariaOwner[owner])
                {
                    continue;
                }

                int team = Main.player[owner].team;
                int occupiedSlots = 0;
                // Incumbents reserve their slots first. Simultaneous incoming owners use
                // player index as a deterministic tie-breaker for the remaining capacity.
                for (int otherOwner = 0; otherOwner < Main.maxPlayers; otherOwner++)
                {
                    if (otherOwner == owner || !activeSariaOwner[otherOwner]
                        || Main.player[otherOwner].team != team)
                    {
                        continue;
                    }

                    bool establishedOwner = !incomingSariaOwner[otherOwner];
                    bool previouslyAcceptedIncomingOwner = otherOwner < owner
                        && !rejectedSariaOwner[otherOwner];
                    if (establishedOwner || previouslyAcceptedIncomingOwner)
                    {
                        occupiedSlots++;
                    }
                }

                if (occupiedSlots >= MaxSariasPerTeam)
                {
                    rejectedSariaOwner[owner] = true;
                }
            }
        }

        private void ApplyAdmissions()
        {
            for (int owner = 0; owner < Main.maxPlayers; owner++)
            {
                Player player = Main.player[owner];
                if (!activeSariaOwner[owner])
                {
                    continue;
                }

                if (rejectedSariaOwner[owner])
                {
                    KillOwnedSarias(owner);
                    admittedSariaIdentity[owner] = -1;
                    admittedTeam[owner] = player.team;
                    continue;
                }

                Projectile admittedSaria = Main.projectile[selectedSariaIndex[owner]];
                admittedSariaIdentity[owner] = admittedSaria.identity;
                admittedTeam[owner] = player.team;
            }
        }

        private static void KillOwnedSarias(int owner)
        {
            int sariaType = ModContent.ProjectileType<Saria>();
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active && projectile.type == sariaType && projectile.owner == owner
                    && !Saria.IsTest(projectile))
                {
                    projectile.Kill();
                }
            }
        }

        private void ResetTracking()
        {
            Array.Fill(admittedSariaIdentity, -1);
            Array.Fill(admittedTeam, -1);
            Array.Fill(selectedSariaIndex, -1);
            Array.Clear(activeSariaOwner, 0, activeSariaOwner.Length);
            Array.Clear(incomingSariaOwner, 0, incomingSariaOwner.Length);
            Array.Clear(rejectedSariaOwner, 0, rejectedSariaOwner.Length);
            trackingInitialized = false;
        }
    }
}
