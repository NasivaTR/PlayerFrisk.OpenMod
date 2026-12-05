using System.Threading.Tasks;
using PlayerFrisk.OpenMod.Services;
using OpenMod.API.Eventing;
using OpenMod.Unturned.Players.Life.Events;
using OpenMod.Unturned.Players.Movement.Events;
using OpenMod.Unturned.Users.Events;
using SDG.Unturned;

namespace PlayerFrisk.OpenMod.Listeners
{
    public sealed class FriskLifecycleListener :
        IEventListener<UnturnedUserDisconnectedEvent>,
        IEventListener<UnturnedPlayerDeathEvent>,
        IEventListener<UnturnedPlayerGestureUpdatedEvent>
    {
        private readonly IFriskService _friskService;

        public FriskLifecycleListener(IFriskService friskService)
        {
            _friskService = friskService;
        }

        public Task HandleEventAsync(object? sender, UnturnedUserDisconnectedEvent @event)
        {
            _friskService.HandlePlayerDisconnected(@event.User.SteamId.m_SteamID);
            return Task.CompletedTask;
        }

        public Task HandleEventAsync(object? sender, UnturnedPlayerDeathEvent @event)
        {
            _friskService.HandlePlayerDied(@event.Player.SteamId.m_SteamID);
            return Task.CompletedTask;
        }

        public Task HandleEventAsync(object? sender, UnturnedPlayerGestureUpdatedEvent @event)
        {
            if (@event.Gesture != EPlayerGesture.SURRENDER_START)
            {
                return Task.CompletedTask;
            }

            Player? rawPlayer = @event.Player?.Player;
            if (rawPlayer?.stance == null || rawPlayer.stance.stance != EPlayerStance.CROUCH)
            {
                return Task.CompletedTask;
            }

            return _friskService.TryGestureFriskAsync(@event.Player!.SteamId.m_SteamID);
        }
    }
}
