-- Mirror veil: redirects an opponent's technique marked with the "reflectable"
-- technique property back onto its user, before it resolves. Allies' techniques
-- are not reflected.
local hooks = {}

-- mirror-veiled token, beforeAction.
function hooks.reflect(ctx)
  local holderId = ctx.sourceOwnerId
  if ctx.isSwitchAction or ctx.targetId ~= holderId then
    return
  end

  local user = ctx.combatant(ctx.userId)
  if user.sideId == ctx.combatant(holderId).sideId then
    return
  end

  local properties = ctx.definitionProperties("technique", ctx.techniqueId)
  if properties == nil or properties.reflectable ~= true then
    return
  end

  ctx.actionExecution.redirectTarget(ctx.userId, "mirror-veil.reflect")
end

return hooks
