using System;
using Cysharp.Threading.Tasks;
using PlayerFrisk.OpenMod.Services;
using OpenMod.API.Users;
using OpenMod.Core.Commands;
using OpenMod.Unturned.Commands;
using OpenMod.Unturned.Users;

namespace PlayerFrisk.OpenMod.Commands
{
    [Command("friskadmin")]
    [CommandDescription("Open a hidden search on any online player.")]
    [CommandSyntax("<player>")]
    [CommandActor(typeof(UnturnedUser))]
    public class SilentFriskCommand : UnturnedCommand
    {
        private readonly IFriskService _friskService;
        private readonly IUserManager _userManager;

        public SilentFriskCommand(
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
            if (Context.Parameters.Length < 1)
            {
                await _friskService.NotifyAdminUsageAsync(viewer);
                return;
            }

            string query = string.Join(" ", Context.Parameters);
            if (await _userManager.FindUserAsync(viewer.Type, query, UserSearchMode.FindByNameOrId) is not UnturnedUser target)
            {
                await _friskService.NotifyPlayerNotFoundAsync(viewer, query);
                return;
            }

            await _friskService.TryFriskSpecificAsync(viewer, target, silentAdmin: true);
        }
    }
}
