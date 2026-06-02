# Technique Matrix

This is the durable public matrix for technique coverage. It uses only original
or fictitious ids and records primitive shape, atoms/guards/formulas, public test
coverage, and known gaps.

| Technique id | Primitive shape | Atoms / guards / formulas used | Public coverage | Gaps |
|---|---|---|---|---|
| `thorn-jab` | Basic hostile damage technique | Affinity/category/power + normal damage model | `OriginalPack_CanRunReferenceEquivalentMechanicsWithOriginalCombatants` | No presentation beyond generic hit timeline. |
| `focus-breath` | Self-target utility placeholder | Self targeting with no effects | `OriginalPack_LoadsRosterTechniquesAndPresentationWithoutCodeRegistration` | Needs richer non-damage utility examples. |
| `phase-guard` | Guard with consecutive-use degradation and token overlay | `ApplyToken`; `chancePercent`; `divide`; `pow`; `tokenStacks`; presentation `showTokenOverlay` | `OriginalPack_CanRunReferenceEquivalentMechanicsWithOriginalCombatants`, `GuardTechnique_BlocksHostileIncomingAction_AndConsecutiveUseCanFail`, `JsonPackLoader_LoadsTokenOverlaySteps` | Bypass categories remain planned. |
| `cinder-ambush` | Conditional priority attack | `FailAction`; `Any`; `Not`; `TargetAlreadyActed`; `TargetPlannedCategoryIs` | `OriginalPack_CanRunReferenceEquivalentMechanicsWithOriginalCombatants`, `ConditionalPriorityAttack_FailsWhenTargetDidNotChooseDamagingActionOrAlreadyActed` | Multi-target formats remain planned. |
| `scatter-caltrops` | Side hazard setter | `ApplyToken` to `targetSide` | `OriginalPack_CanRunReferenceEquivalentMechanicsWithOriginalCombatants`, `SideHazard_DamagesIncomingGroundedCombatant_OnSwitchIn` | Layer caps and affinity-scaled hazard formulas remain planned. |
| `status-shield` | Side-scoped blocker for tagged token applications | `ApplyToken` to `userSide`; side token effect with `BlockTokenApplication` and token tag `major-status` | `TokenApplicationBlocker_PreventsMatchingTaggedToken`, `JsonPackLoader_LoadsTokenApplicationBlockers` | Exclusivity, reflection, redirection, and bypass policy remain planned. |
| `solar-lance` | Charge/release attack with field bypass, synced impact cue, camera emphasis, and impact particles | `QueueContinuation`; `All`; `Not`; `IsContinuationRelease`; `FieldHasToken`; presentation `syncBattleEvent`, `shakeCamera`, `zoomCamera`, and `emitParticles` | `OriginalPack_SupportsChargeSkipMultiHitCriticalAndSelfDefeatFromJson`, `ContinuationTechnique_ChargesThenReleases_UnlessFieldTokenSkipsCharge`, `JsonPackLoader_LoadsBattleEventSyncStepsForImpactFrames`, `JsonPackLoader_LoadsCameraShakeAndZoomSteps`, `JsonPackLoader_LoadsParticleEmissionSteps` | Interruption and richer bypass rules remain planned. |
| `relay-shift` | Active switch plus tagged state transfer | `SwitchActive`; `TransferTokens`; token tag `transferable` | `OriginalPack_CanRunReferenceEquivalentMechanicsWithOriginalCombatants`, `RelayTechnique_SwitchesAndTransfersOnlyTaggedTokens` | Full stat/volatile transfer policy remains planned. |
| `drag-away` | Forced active replacement fixture | `ForceSwitch` targeting `target` with `firstLiving` or `randomLiving` replacement policy | `ForceSwitch_EjectsTargetIntoFirstLivingReserve`, `ForceSwitch_RandomLivingPolicyUsesBattleRandomSource`, `JsonPackLoader_LoadsForceSwitchEffects`, `JsonPackLoader_LoadsForceSwitchReplacementPolicy` | Blockers and richer drag rules remain planned. |
| `triple-spark` | Fixed multi-hit attack | `SetHitCount` in `DetermineHitCount` with constant formula | `OriginalPack_SupportsChargeSkipMultiHitCriticalAndSelfDefeatFromJson`, `MultiHitAtom_RepeatsDamageResolutionWithInspectableHitTraces` | None for fixed-count shape. |
| `scatter-sparks` | Weighted random multi-hit attack | `SetHitCount` in `DetermineHitCount` with `weightedRandom` formula | `OriginalPack_SupportsChargeSkipMultiHitCriticalAndSelfDefeatFromJson`, `MultiHitAtom_CanUseWeightedRandomHitCounts`, `JsonPackLoader_LoadsWeightedRandomHitCountFormulas` | None for weighted hit-count shape. |
| `precision-cut` | High-critical attack | `ModifyCriticalStage`; damage trace modifier | `OriginalPack_SupportsChargeSkipMultiHitCriticalAndSelfDefeatFromJson`, `CriticalStageAtom_CanForceCriticalDamageWithoutHardcodingTechniqueIds` | Richer critical-stage modifiers remain planned. |
| `core-overload` | Self-defeat attack | Normal damage + `SelfFaint` | `OriginalPack_SupportsChargeSkipMultiHitCriticalAndSelfDefeatFromJson`, `SelfFaintAtom_CanModelExplosionStyleTechnique` | Faint replacement flow remains planned. |
| `vital-siphon` | Damage-based drain fixture | `Heal`; `DamageDealt`; `Max`; `Divide`; `DamageDealt` guard | `DamageDealtFormula_CanDriveDrainAndRecoilEffects` | Public sample pack does not yet include this technique. |
| `risk-charge` | Damage-based recoil fixture | `DealDamage`; `DamageDealt`; `Max`; `Divide`; `DamageDealt` guard | `DamageDealtFormula_CanDriveDrainAndRecoilEffects` | Public sample pack does not yet include this technique. |
| `mend-core` | Max-health self recovery fixture | `Heal`; `MaxHealth`; `Divide`; `ActionHit` guard | `MaxHealthFormula_CanDriveSelfRecoveryAfterSuccessfulAction` | Public sample pack does not yet include this technique. |
| `keen-edge` | Base critical chance fixture | `ModifyCriticalStage`; base critical table | `CriticalStageAtom_CanOptIntoBaseCriticalChance` | Critical chance table is generic but still minimal. |

Rows marked as fixtures are public, fictitious test techniques used to lock a
reusable primitive before a pack author maps it into real content.
