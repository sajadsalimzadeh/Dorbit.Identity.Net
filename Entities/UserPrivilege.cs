using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using Dorbit.Framework.Entities;
using Dorbit.Framework.Entities.Abstractions;
using Dorbit.Framework.Utils.Json;

namespace Dorbit.Identity.Entities;

[Table(nameof(UserPrivilege), Schema = "identity")]
public class UserPrivilege : FullEntity
{
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public bool IsFullAccess { get; set; }

    [ForeignKey(nameof(UserId))]
    public UserBase User { get; set; }
    
    [JsonField]
    public List<Guid> RoleIds { get; set; }
    
    [JsonField]
    public List<string> Accessibility { get; set; }
}