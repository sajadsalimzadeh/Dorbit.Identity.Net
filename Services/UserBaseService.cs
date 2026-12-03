using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Dorbit.Framework.Attributes;
using Dorbit.Framework.Contracts.Messages;
using Dorbit.Framework.Contracts.Notifications;
using Dorbit.Framework.Exceptions;
using Dorbit.Framework.Extensions;
using Dorbit.Framework.Services;
using Dorbit.Framework.Utils.Cryptography;
using Dorbit.Identity.Contracts.Otps;
using Dorbit.Identity.Contracts.Privileges;
using Dorbit.Identity.Contracts.Users;
using Dorbit.Identity.Databases.Abstractions;
using Dorbit.Identity.Entities;
using Dorbit.Identity.Repositories;
using Dorbit.Identity.Services.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Dorbit.Identity.Services;

[ServiceRegister]
public class UserBaseService(
    OtpService otpService,
    MessageManager messageManager,
    TokenRepository tokenRepository,
    IIdentityDbContext identityDbContext,
    UserBaseRepository userBaseRepository,
    TranslationService translationService,
    NotificationService notificationService,
    UserPrivilegeRepository userPrivilegeRepository,
    IUserServiceWrapper userServiceWrapper = null)
{
    public async Task<UserBase> AddAsync(UserBaseAddRequest request)
    {
        userServiceWrapper?.OnAddExecutingAsync(request).Wait();
        var existsUser = await userBaseRepository.GetByUsernameAsync(request.Username);
        if (existsUser is not null && !existsUser.IsDeleted) throw new OperationException(IdentityErrors.UserExists);
        var user = request.MapTo(existsUser ?? identityDbContext.CreateNewUser());
        user.PasswordSalt = Guid.NewGuid().ToString();
        user.Username = user.Username.ToLower();
        request.Password ??= new Random().NextNumber(12);
        user.PasswordHash = HashUtil.PasswordV2(request.Password, user.PasswordSalt);

        if (user.Username.Contains("@"))
        {
            user.Email = user.Username;
        }
        else if (IsCellphoneUsername(user.Username))
        {
            user.Cellphone = user.Username;
        }

        EnqueueWelcomeMessage(request.Username, request.Password);

        if ((request.ValidateTypes & UserValidateTypes.Cellphone) > 0 && !string.IsNullOrEmpty(user.Cellphone))
            user.CellphoneVerificationTime = DateTime.UtcNow;

        if ((request.ValidateTypes & UserValidateTypes.Email) > 0 && !string.IsNullOrEmpty(user.Email))
            user.EmailVerificationTime = DateTime.UtcNow;

        if ((request.ValidateTypes & UserValidateTypes.Authenticator) > 0 && !string.IsNullOrEmpty(request.AuthenticatorKey))
            user.AuthenticatorVerificationTime = DateTime.UtcNow;

        user.IsDeleted = false;
        using var dbTransaction = userBaseRepository.DbContext.BeginTransaction();
        user = await userBaseRepository.SaveAsync(user);
        if (request.RoleIds.IsNotNullOrEmpty())
        {
            await userPrivilegeRepository.InsertAsync(new UserPrivilege()
            {
                UserId = user.Id,
                RoleIds = request.RoleIds,
            });
        }
        await dbTransaction.CommitAsync();
        return user;
    }
    
    public async Task RemoveAsync(Guid id)
    {
        var admin = await userBaseRepository.GetAdminAsync();
        if (admin.Id == id) throw new OperationException(IdentityErrors.CanNotRemoveAdminUser);
        using var transaction = userBaseRepository.DbContext.BeginTransaction();
        await userPrivilegeRepository.BulkDeleteAsync(x => x.UserId == id);
        await tokenRepository.BulkDeleteAsync(x => x.UserId == id);
        await userBaseRepository.DeleteAsync(id);
        await transaction.CommitAsync();
    }

    public void EnqueueWelcomeMessage(string username, string password)
    {
        if (username.Contains("@"))
        {
            messageManager.Enquee(new MessageEmailRequest()
            {
                Receiver = username,
                TemplateType = "Welcome",
                Args = [username, password],
            });
        }
        else if (IsCellphoneUsername(username))
        {
            messageManager.Enquee(new MessageSmsRequest()
            {
                Receiver = username,
                TemplateType = "Welcome",
                Args = [username, password],
            });
        }
    }

    private static bool IsCellphoneUsername(string username) => Regex.IsMatch(username, @"^09[0-9]{9}$");

    public async Task<UserBase> ResetPasswordAsync(UserResetPasswordRequest request)
    {
        var user = await userBaseRepository.Set().FirstOrDefaultAsync(x => x.Id == request.Id);
        user.PasswordSalt = Guid.NewGuid().ToString();
        user.PasswordHash = HashUtil.PasswordV2(request.Password, user.PasswordSalt);
        if (request.IsSendMessage) EnqueueWelcomeMessage(user.Username, request.Password);
        await userBaseRepository.UpdateAsync(user);
        return user;
    }

    public async Task<UserBase> InActiveAsync(UserDeActiveRequest request)
    {
        var user = await userBaseRepository.GetByIdAsync(request.Id);
        var admin = await userBaseRepository.GetAdminAsync();
        if (admin.Id == user.Id) throw new OperationException(IdentityErrors.CanNotDeActiveAdmin);
        user.Status = UserStatus.InActive;
        user.Message = request.Message;
        return await userBaseRepository.UpdateAsync(user);
    }

    public async Task<UserBase> ActiveAsync(UserBaseActiveRequest request)
    {
        var user = await userBaseRepository.GetByIdAsync(request.Id);
        user.Status = UserStatus.Active;
        user.Message = request.Message;
        return await userBaseRepository.UpdateAsync(user);
    }

    public async Task<UserBase> SetMessageAsync(UserMessageRequest request)
    {
        var user = await userBaseRepository.GetByIdAsync(request.Id);
        user.Message = request.Message;
        return await userBaseRepository.UpdateAsync(user);
    }

    public async Task PushNotificationAsync(List<Guid> userIds, NotificationRequest request, Dictionary<string, string> translationArguments = null)
    {
        var users = await userBaseRepository.Set().Where(x => userIds.Contains(x.Id)).Select(x => new UserBase()
        {
            NotifySubscriptions = x.NotifySubscriptions
        }).ToListAsync();
        await PushNotificationAsync(users, request, translationArguments);
    }

    public Task PushNotificationAsync(List<UserBase> users, NotificationRequest request, Dictionary<string, string> translationArguments = null)
    {
        foreach (var user in users.Where(x => x.NotifySubscriptions != null))
        {
            foreach (var subscription in user.NotifySubscriptions)
            {
                notificationService.Enqueue(new NotificationStoreItem()
                {
                    Subscription = subscription,
                    Request = new NotificationRequest()
                    {
                        Title = translationService.TranslateLocale(request.Title, user.Locale, translationArguments),
                        Body = translationService.TranslateLocale(request.Body, user.Locale, translationArguments),
                        Icon = request.Icon,
                        Data = new Dictionary<string, string>
                        {
                            { "Url", request.Url }
                        }
                    }
                });
            }
        }

        return Task.CompletedTask;
    }

    public async Task VerifyAsync(Guid id, UserVerifyRequest request)
    {
        var user = await userBaseRepository.GetByIdAsync(id);

        if (await userBaseRepository.Set().AnyAsync(x => x.Cellphone == request.Receiver && x.Id != user.Id))
            throw new OperationException(IdentityErrors.UserWithSameCellphoneExists);

        if (await otpService.ValidateAsync(request))
        {
            user.Infos ??= new();

            if (request.Infos is not null)
            {
                foreach (var info in request.Infos)
                {
                    user.Infos[info.Key] = info.Value;
                }
            }

            if (request.Type == OtpType.Email)
            {
                user.Email = request.Receiver;
                user.EmailVerificationTime = DateTime.UtcNow;
            }
            else if (request.Type == OtpType.Cellphone)
            {
                user.Cellphone = request.Receiver;
                user.CellphoneVerificationTime = DateTime.UtcNow;
            }

            await userBaseRepository.UpdateAsync(user);
        }
    }

    public async Task<UserPrivilege> SavePrivilegeAsync(PrivilegeSaveRequest request)
    {
        request.Accessibility = request.Accessibility?.Select(x => x.ToLower()).ToList();
        if (request.Id.HasValue)
        {
            var privilege = await userPrivilegeRepository.Set(false).GetByIdAsync(request.Id.Value);
            if (privilege is not null)
            {
                privilege.IsDeleted = false;
                return await userPrivilegeRepository.UpdateAsync(privilege.PatchObject(request));
            }
        }

        return await userPrivilegeRepository.InsertWithPatchObjectAsync(request);
    }
}
