using System;
using Cysharp.Threading.Tasks;
using OpenMod.Core.Commands;
using OpenMod.Unturned.Commands;
using OpenMod.Unturned.Users;
using PlayerFrisk.OpenMod.Services;

namespace PlayerFrisk.OpenMod.Commands
{
    [Command("friskaccept")]
    [CommandDescription("Accept a pending consent search request.")]
    [CommandActor(typeof(UnturnedUser))]
    public class FriskAcceptCommand : UnturnedCommand
    {
        private readonly IFriskService _friskService;

        public FriskAcceptCommand(
            IFriskService friskService,
            IServiceProvider serviceProvider) : base(serviceProvider)
        {
            _friskService = friskService;
        }

        protected override async UniTask OnExecuteAsync()
        {
            var target = (UnturnedUser)Context.Actor;
            await _friskService.AcceptFriskRequestAsync(target);
        }
    }
}
