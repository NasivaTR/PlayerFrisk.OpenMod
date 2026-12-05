using System;
using Cysharp.Threading.Tasks;
using OpenMod.API.Users;
using OpenMod.Core.Commands;
using OpenMod.Unturned.Commands;
using OpenMod.Unturned.Users;
using PlayerFrisk.OpenMod.Services;

namespace PlayerFrisk.OpenMod.Commands
{
    [Command("frisk")]
    [CommandDescription("Pat down the player in your crosshair or send a consent search request.")]
    [CommandSyntax("[player]")]
    [CommandActor(typeof(UnturnedUser))]
    public class FriskCommand : UnturnedCommand
    {
        private readonly IFriskService _friskService;
        private readonly IUserManager _userManager;

        public FriskCommand(
            IFriskService friskService,
            IUserManager userManager,
            IServiceProvider serviceProvider) : base(serviceProvider)
        {
            _friskService = friskService;
            _userManager = userManager;
        }

        protected override async UniTask OnExecuteAsync()
        {
            var viewer = (UnturnedUser)Context.Actor;
            if (Context.Parameters.Length == 0)
            {
                await _friskService.TryFriskLookTargetAsync(viewer);
                return;
            }

            string query = string.Join(" ", Context.Parameters).Trim();
            if (string.IsNullOrEmpty(query))
            {
                await _friskService.TryFriskLookTargetAsync(viewer);
                return;
            }

            if (await _userManager.FindUserAsync(viewer.Type, query, UserSearchMode.FindByNameOrId) is not UnturnedUser target)
            {
                await _friskService.NotifyFriskPlayerNotFoundAsync(viewer, query);
                return;
            }

            await _friskService.SendFriskRequestAsync(viewer, target);
        }
    }
}
