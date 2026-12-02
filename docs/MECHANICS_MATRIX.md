# Mechanics Matrix

This matrix records reusable mechanic shapes the public DSL can represent without
source-specific vocabulary. For technique-by-technique coverage, see
`docs/TECHNIQUE_MATRIX.md`.

| Mechanic shape | SuppaBattle representation | Public coverage |
|---|---|---|
| Affinity matchups | `AffinityDefinition` + `AffinityChart` | `AffinityChart_AndDamageModel_AreRulesetData` |
| Level-scaled stat-ratio damage | `DamageModel.LevelScaled` with level stat, stat ratio, affinity, and same-affinity multiplier | `LevelScaledDamageModel_UsesLevelStatRatioAffinityAndSameAffinityBonus` |
| Per-technique effectiveness overrides | `TechniqueDefinition.AffinityMultiplierOverrides` / JSON `affinityOverrides` | `TechniqueAffinityOverrides_ReplaceChartMultiplierForSpecificDefenderAffinities` |
| Resource consumption | `TechniqueDefinition.BaseResource` initializes combatant resources; `ResourceCost` decrements on use | `TechniqueResources_DecrementOnUseAndBlockWhenEmpty` |
| All-active-empty resource fallback | `ResourceExhaustionPolicy.FallbackTechniqueId` / JSON `resourceExhaustion.fallbackTechniqueId` executes a configured fallback technique when no active technique can pay its cost | `ResourceExhaustionFallback_UsesConfiguredTechniqueWhenAllActiveTechniquesAreEmpty`, `ResourceExhaustionFallback_DoesNotReplaceOneEmptyTechniqueWhenAnotherActiveTechniqueCanPay` |
| Accuracy bypass | `TechniqueDefinition.BypassAccuracyCheck` skips the base accuracy roll | `AccuracyBypass_AllowsTechniquesToHitWithoutRolling` |
| No-effect damage messaging | zero affinity multiplier emits `TechniqueHadNoEffect` and leaves health unchanged | `ZeroAffinityDamage_AddsNoEffectMessageAndLeavesTargetHealthUnchanged` |
| Bounded stat stages | `ModifyStatStage` atom with clamped per-stat stage state | `StatStageAtom_ClampsAndAffectsDamageStats` |
| Accuracy/evasion stages | accuracy hit chance applies user `accuracy` and target `evasion` stages | `AccuracyAndEvasionStages_ModifyHitChance` |
| Major status residuals and action locks | combatant tokens with `ModifyDamage`, `ModifyActionStat`, `FailAction`, `ClearToken`, `EndRound` direct damage, source-owner guards, and token-tag guards | `BurnToken_ModifiesPhysicalDamageAndDealsResidualDamage`, `ParalysisToken_CanReduceActionStatAndBlockActionByChance`, `SleepPoisonAndFreezeTokens_BlockExpireDamageAndClearThroughReusableAtoms` |
| Tagged token-application blockers | combatant, side, field, or trait effects with `BlockTokenApplication` can prevent newly applied tokens whose definitions carry a matching tag | `TokenApplicationBlocker_PreventsMatchingTaggedToken`, `JsonPackLoader_LoadsTokenApplicationBlockers` |
| Active/living combatant effect eligibility | combatant trait/token effects default to active, non-defeated combatants (preserving `SwitchIn`/`SwitchOut` participants) with orthogonal `TriggerWhileBenched` and `TriggerWhileDefeated` opt-in flags; recipient `BlockTokenApplication` blockers remain active for living recipients (including benched recipients) and skip defeated recipients unless `TriggerWhileDefeated` is set; normal active/side/field `EndRound` passes skip sides whose active combatant is defeated while opted-in benched/defeated `EndRound` effects run once per round with `User = combatant` | `Benched_combatant_trait_and_token_effects_do_not_trigger_in_combat_or_end_round_by_default`, `TriggerWhileBenched_allows_living_bench_effects_once_per_round_without_field_tokens_and_stops_when_defeated`, `TriggerWhileDefeated_allows_defeated_active_aftermath_and_stops_after_replacement`, `Combatant_token_application_blockers_protect_living_benched_recipients_and_skip_defeated_unless_opted_in`, `EndRound_force_switch_runs_field_end_round_effects_for_the_newly_active_replacement` |
| Bench-aware token duration ticking | `TokenDefinition.TickWhileBenched` (`tickWhileBenched`, default `false`) pauses timed combatant tokens on the bench, resumes when active again, and skips defeated combatants while keeping side and field tokens ticking every round | `Timed_combatant_tokens_pause_on_bench_and_resume_when_switched_back_in`, `TickTokens_respects_TickWhileBenched_skips_defeated_combatants_and_ticks_side_and_field_tokens`, `JsonPackLoader_AndComposer_LoadAndPreserveEligibilityAndBenchTickingFlags` |
| Volatile conditions | combatant tokens with `FailAction`, `DamageAndFailAction`, `Heal`, token-source selectors, switch-action guards, continuation tokens, and invulnerability guards | `VolatileTokens_ModelFlinchConfusionAndFocusEnergy`, `LeechSeedToken_DamagesHolderAndHealsTokenSource`, `TrappingAndInvulnerabilityTokens_BlockSwitchesAndHostileActions` |
| Weather-style field state | field tokens with technique-affinity damage modifiers, end-round direct damage, affinity-tag immunities, replacement, and trait hooks | `FieldWeatherTokens_ModifyDamageAndApplyResidualDamage`, `WeatherTechnique_ReplacesPreviousWeatherFieldToken` |
| Terrain-style field state | field tokens with grounded/airborne guards around token application | `FieldTerrainTokens_BlockGroundedStatusWhileAllowingAirborneTargets`, `TerrainTechnique_ReplacesPreviousTerrainFieldToken` |
| Side screens and hazard clearing | side tokens with source-side guards, incoming damage modifiers, and `ClearToken` atoms for same-side hazard removal | `SideScreensAndRapidSpinClearing_UseSideTokensAndClearTokenAtoms` |
| Layered hazards | side token stacks can be read by formulas during switch-in hooks | `LayeredSideHazards_UseSideTokenStacksForSwitchInDamage` |
| Preset stat derivation | `StatDerivationDefinition` + `StatProfileDefinition` derive stats from base stats, level, individual values, and effort values | `PresetCombatantCreation_DerivesStatsFromBaseStatsBuildValuesAndProfile` |
| Protection with consecutive degradation | combatant tokens + guarded `ApplyToken` chance formula | `GuardTechnique_BlocksHostileIncomingAction_AndConsecutiveUseCanFail` |
| Conditional priority attack | priority + `FailAction` guarded by target plan/acted state | `ConditionalPriorityAttack_FailsWhenTargetDidNotChooseDamagingActionOrAlreadyActed` |
| Fixed multi-hit | `SetHitCount` atom in `DetermineHitCount` with a constant formula | `MultiHitAtom_RepeatsDamageResolutionWithInspectableHitTraces` |
| Weighted random multi-hit | `SetHitCount` atom in `DetermineHitCount` with a `weightedRandom` formula | `MultiHitAtom_CanUseWeightedRandomHitCounts`, `JsonPackLoader_LoadsWeightedRandomHitCountFormulas` |
| Damage-based drain and recoil | `damageDealt` formula plus `max` formula composed with `Heal`/`DealDamage` after action | `DamageDealtFormula_CanDriveDrainAndRecoilEffects` |
| Self recovery | `Heal` atom using `maxHealth / 2` after a successful self-target action | `MaxHealthFormula_CanDriveSelfRecoveryAfterSuccessfulAction` |
| Base critical chance | `ModifyCriticalStage` atom moves an eligible technique from no-crit default into the base critical table | `CriticalStageAtom_CanOptIntoBaseCriticalChance` |
| Increased criticality | `ModifyCriticalStage` atom + damage trace modifier | `CriticalStageAtom_CanForceCriticalDamageWithoutHardcodingTechniqueIds` |
| Entry hazards | side token with `SwitchIn` direct-damage effect | `SideHazard_DamagesIncomingGroundedCombatant_OnSwitchIn` |
| Charge/release techniques | `QueueContinuation` + `IsContinuationRelease`/field-token guards | `ContinuationTechnique_ChargesThenReleases_UnlessFieldTokenSkipsCharge` |
| Relay | `SwitchActive` + tagged `TransferTokens` | `RelayTechnique_SwitchesAndTransfersOnlyTaggedTokens` |
| Forced active replacement | `ForceSwitch` ejects an active actor into the first living reserve or a deterministic random living reserve, fires switch hooks, clears pending continuations, and cancels the outgoing actor's planned action | `ForceSwitch_EjectsTargetIntoFirstLivingReserve`, `ForceSwitch_RandomLivingPolicyUsesBattleRandomSource`, `JsonPackLoader_LoadsForceSwitchEffects`, `JsonPackLoader_LoadsForceSwitchReplacementPolicy` |
| Self defeat | normal damage + `SelfFaint` atom | `SelfFaintAtom_CanModelExplosionStyleTechnique` |
| Trait/loadout slots | `TraitSlotDefinition`, trait `slotId`, and `traitsBySlot` strict validation | `JsonPackLoader_LoadsTraitSlotsAndSlotEffects`, `ContentPackValidator_StrictModeReportsTraitSlotMismatches` |
| Switch traits | trait effects using `SwitchIn`, `SwitchOut`, `OpponentActive`, stat-stage changes, and token-tag clearing | `TraitSlots_CanModelSwitchInAndSwitchOutPassives` |
| Equipment triggers | trait effects using end-round healing, trait activation, slot clearing, and token-tag clearing | `EquipmentTraits_CanHealAndConsumeTheirSlot` |
| Trait combat modifiers | trait effects using plan-priority, modify-damage, after-hit reactions, and trait-sourced events/damage | `TraitEffects_CanModifyActionOrderDamageAndReactAfterHits` |
| Contact-sensitive reactions | content-defined interaction tags plus `TechniqueHasTag` guards on after-hit trait effects | `TraitEffects_CanModifyActionOrderDamageAndReactAfterHits` |
| Technique locks | generic technique-lock atoms and mismatch guard remember the selected technique until cleared | `TechniqueLockAtoms_BlockMismatchedTechniqueUntilCleared` |
| Immediate consumable cleanup | action-phase trait-slot clearing plus token-tag clearing can consume equipment before the holder's pending action resolves | `EquipmentTraits_CanHealAndConsumeTheirSlot` |
| Full pluggable roster | `combatants` array in `pack.json` + `CreateCombatant` | `OriginalPack_LoadsRosterTechniquesAndPresentationWithoutCodeRegistration` |
| Pack-loaded equivalent mechanics | original `aether-circuit` techniques loaded from JSON | `OriginalPack_CanRunReferenceEquivalentMechanicsWithOriginalCombatants` |
| Partial-pack authoring warnings | `ContentPackValidator.ValidateAuthoring` reports unresolved `missing-*` references as warnings | `ContentPackValidator_AuthoringModeReportsUnresolvedPartialReferencesAsWarnings` |
| Composed-pack graph validation | `ContentPackValidator.ValidateStrict` over composed rules and presentation | `ContentPackValidator_StrictModeReportsUnresolvedComposedReferences` |
| JSON-authored status primitives | pack JSON can load selectors, damage/action-stat modifiers, token clearing, healing, damage-and-fail atoms, token-tag guards, switch-action guards, and action-hit/damage-dealt guards | `JsonPackLoader_LoadsStatusEffectPrimitives` |
| Presentation anchors | projectile and flash steps parse standard battle/layout anchors; flash also loads optional opacity | `JsonPackLoader_LoadsBattleLayoutAnchorsForPresentationSteps` |
| Presentation event sync | `syncBattleEvent` steps align impact frames with runtime battle events and declare hit-pause timing | `JsonPackLoader_LoadsBattleEventSyncStepsForImpactFrames` |
| Presentation camera controls | `shakeCamera` and `zoomCamera` steps add scene or anchor-focused camera emphasis without asset references | `JsonPackLoader_LoadsCameraShakeAndZoomSteps` |
| Token-driven presentation overlays | `showTokenOverlay` links token ids to overlay assets, target anchors, layers, duration, and looping | `JsonPackLoader_LoadsTokenOverlaySteps` |
| Persistent visual attachment definitions | `visualAttachments` links combatant, side, or field tokens to pack-authored assets, anchors, layers, and looping | `JsonPackLoader_LoadsPersistentVisualAttachments`, `Battle_action_mounts_projected_persistent_visual_attachments_during_playback` |
| Actor sprite playback control | `setActorAnimationPaused` pauses or resumes actor sprite playback as a generic presentation primitive | `JsonPackLoader_LoadsActorAnimationPauseSteps` |
| Particle presentation bursts | `emitParticles` links a particle asset to an origin anchor, count, spread radius, duration, lifetime, and layer | `JsonPackLoader_LoadsParticleEmissionSteps` |

Before adding a one-off native mechanic, add a failing test here first. If it can
be expressed by composing existing atoms, prefer content. If not, add a reusable
atom, guard, or formula primitive.
