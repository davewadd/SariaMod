# Saria actuated tile probes, October 13, 2026

The user reported that Saria's probes still reacted to actuated tiles. The native head and body collision routines already ignore inactive tiles, as do the existing Follow path occupancy and platform-drop support checks. No replacement collision solver is needed.

The custom foot/proximity scan in SariaDetector filtered IsActuated only when its movement-contact flag was true. Manual Link Cable used that path, while ordinary Evaluate and ApplyFollowing used the same scan with the flag false. Consequently an inactive block or platform could still produce foot contact or yellow pull during ordinary following, and false foot priority could suppress a real head probe. The custom scan now ignores IsActuated unconditionally. Its existing furniture, slope, platform and drop-through distinctions remain unchanged. The private EvaluateCore parameter is named movementContact to match its remaining purpose.

Two related custom checks had the same omission: CalcWallSafeClose counted inactive full-block wall columns, and the pathfinder's support preference counted inactive platforms/furniture tops. Both now require a tile that is not actuated. The native head/body sweeps, geometry, route algorithm, probe priorities and movement equations remain unchanged. Tiles that merely have an actuator but remain active still participate normally.

Tests/SariaActuatedProbeRuntimeTests.cs adds CheckActuatedTileProbes to the existing partial runtime suite. It covers all four probes, pink/green/yellow zones, both directions, full/half blocks, all solid slope shapes, flat/half/sloped platforms, furniture, and immediate reactivation across ordinary, movement and platform-drop evaluation. Additional cases compare ordinary following corrections with empty space, verify that a false inactive floor cannot suppress a real head collision, exercise native head/body movement, and check nearby wall clearance and path support costs.

The parent agent owns the integration build and runtime execution. No live game, UI, image generation, branch changes or commits were used for this correction.
