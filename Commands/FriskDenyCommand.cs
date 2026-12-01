using System;
using Cysharp.Threading.Tasks;
using OpenMod.Core.Commands;
using OpenMod.Unturned.Commands;
using OpenMod.Unturned.Users;
using PlayerFrisk.OpenMod.Services;

namespace PlayerFrisk.OpenMod.Commands
{
    [Command("friskdeny")]
    [CommandDescription("Decline a pending consent search request.")]
    [CommandActor(typeof(UnturnedUser))]
    public class FriskDenyCommand : UnturnedCommand
    {
        private readonly IFriskService _friskService;

        public FriskDenyCommand(
            IFriskService friskService,
            IServiceProvider serviceProvider) : base(serviceProvider)
        {
            _friskService = friskService;
        }

        protected override async UniTask OnExecuteAsync()
        {
            var target = (UnturnedUser)Context.Actor;
            await _friskService.DenyFriskRequestAsync(target);
        }
    }
}
