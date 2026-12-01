using System;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using OpenMod.API.Permissions;
using OpenMod.API.Plugins;
using OpenMod.Unturned.Plugins;
using PlayerFrisk.OpenMod.Patches;
using PlayerFrisk.OpenMod.Services;

[assembly: PluginMetadata("PlayerFrisk.OpenMod", DisplayName = "PlayerFrisk", Author = "Nasiva", Description = "Safely inspect and manage another player's inventory in real time.")]

namespace PlayerFrisk.OpenMod
{
    public class PlayerFriskPlugin : OpenModUnturnedPlugin
    {
        private const string HarmonyId = "PlayerFrisk.OpenMod";

        private readonly IConfiguration _configuration;
        private readonly ILogger<PlayerFriskPlugin> _logger;
        private readonly IPermissionRegistry _permissionRegistry;
        private readonly IServiceProvider _serviceProvider;
        private Harmony? _harmony;
        private IDisposable? _configReloadSubscription;

        public PlayerFriskPlugin(
            IConfiguration configuration,
            ILogger<PlayerFriskPlugin> logger,
            IPermissionRegistry permissionRegistry,
            IServiceProvider serviceProvider) : base(serviceProvider)
        {
            _configuration = configuration;
            _logger = logger;
            _permissionRegistry = permissionRegistry;
            _serviceProvider = serviceProvider;
        }

        protected override UniTask OnLoadAsync()
        {
            RegisterConfiguredPermissions();
            _configReloadSubscription = ChangeToken.OnChange(_configuration.GetReloadToken, RegisterConfiguredPermissions);

            _harmony = new Harmony(HarmonyId);
            _harmony.PatchAll(typeof(FriskStoragePatches).Assembly);
            FriskStoragePatches.Attach();

            if (!_configuration.GetValue("silentMode", true))
            {
                _logger.LogInformation("PlayerFrisk.OpenMod loaded.");
            }

            return UniTask.CompletedTask;
        }

        protected override UniTask OnUnloadAsync()
        {
            _configReloadSubscription?.Dispose();
            _configReloadSubscription = null;

            if (_serviceProvider.GetService<IFriskService>() is IFriskService svc)
            {
                svc.Shutdown();
            }

            FriskStoragePatches.Detach();
            FriskStoragePatches.Reset();
            _harmony?.UnpatchAll(HarmonyId);

            if (!_configuration.GetValue("silentMode", true))
            {
                _logger.LogInformation("PlayerFrisk.OpenMod unloaded.");
            }

            return UniTask.CompletedTask;
        }

        private void RegisterConfiguredPermissions()
        {
            RegisterPermissionIfValid("playerfrisk.check", "Allows searching nearby cuffed or surrendered players with /frisk.");
            RegisterPermissionIfValid("playerfrisk.admin", "Allows silent /friskadmin search and full inventory management.");
            RegisterPermissionIfValid(_configuration.GetValue<string>("policePermission") ?? "playerfrisk.police", "Receives police alerts when non-police players frisk someone.");
            RegisterPermissionIfValid(_configuration.GetValue<string>("staffPermission") ?? "playerfrisk.staff", "Receives staff alerts when searches occur.");
            RegisterPermissionIfValid(_configuration.GetValue<string>("itemAccessPermission") ?? "playerfrisk.items", "Allows taking and placing items during /frisk even when restricted by config.");
            RegisterPermissionIfValid(_configuration.GetValue<string>("hiddenItemsPermission") ?? "playerfrisk.hidden", "Allows viewing filtered items during searches.");
        }

        private void RegisterPermissionIfValid(string? permission, string description)
        {
            if (!string.IsNullOrWhiteSpace(permission))
            {
                _permissionRegistry.RegisterPermission(this, permission.Trim(), description);
            }
        }
    }
}
