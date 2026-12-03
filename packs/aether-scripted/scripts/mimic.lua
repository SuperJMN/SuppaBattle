-- Mimic shift: the user takes the target's full form (archetype, affinities,
-- stats except health, stat stages, techniques and traits).
local hooks = {}

-- mimic-shift, afterAction.
function hooks.copy(ctx)
  if ctx.targetId == nil or not ctx.ops.copyForm(ctx.targetId, ctx.userId, ctx.techniqueId) then
    ctx.ops.emitEvent("actionFailed", ctx.userId, ctx.targetId, ctx.techniqueId, "mimic-shift.failed")
  end
end

return hooks
