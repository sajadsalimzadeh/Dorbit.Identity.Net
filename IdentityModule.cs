using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Dorbit.Framework.Attributes;
using Dorbit.Framework.Contracts.Settings;
using Dorbit.Framework.Services.Abstractions;
using Dorbit.Framework.Utils.Cryptography;

namespace Dorbit.Identity;

[ServiceSingleton]
public class IdentityModule : IModule
{
    private static readonly AesHelper AesHelper = new("xZncxnz4Kct2UEVJdF1oisdVZOYb6KGqiHO2t9RROMQa5a5C1a"u8.ToArray());

    public Guid Id { get; } = Guid.Parse("9cc916ec-22e7-42d2-a3a9-6620db741bac");
    public string Name => "Identity";
    public string Version => "1.0.0";
    
    public byte[] Encrypt(byte[] data)
    {
        return AesHelper.Encrypt(data);
    }

    public byte[] Decrypt(byte[] data)
    {
        return AesHelper.Decrypt(data);
    }

    public async Task<List<SettingDefinition>> GetAllSettingDefinitionAsync()
    {
        return
        [
            new SettingDefinition()
            {
                Key = IdentitySettings.OtpTemplateType,
                Type = SettingType.String,
                Access = "Setting-Identity-OtpTemplateType",
                DefaultValue = "otp"
            }
        ];
    }

    public Task<List<string>> GetAllTranslationItemAsync()
    {
        return Task.FromResult(new List<string>());
    }
}