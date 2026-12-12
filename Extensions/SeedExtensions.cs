using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Dorbit.Identity.Entities;
using Dorbit.Identity.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Dorbit.Identity.Extensions;

public static class SeedExtensions
{
    private static readonly object SeedLock = new { };

    public static Task SeedAccessAsync(this AccessRepository accessRepository, string filename)
    {
        lock (SeedLock)
        {
            var allAccesses = accessRepository.Set().Include(x => x.Parent).ToList();

            async Task ImportAsync(ICollection<Access> accesses, Access parent)
            {
                if (accesses is null) return;
                foreach (var access in accesses)
                {
                    var children = access.Children;
                    access.Children = null;
                    var existsParent = allAccesses.FirstOrDefault(x => x.Name == access.Name && x.Parent?.Name == parent?.Name);
                    if (existsParent is not null)
                    {
                        if (!string.IsNullOrWhiteSpace(access.Description) && existsParent.Description != access.Description)
                        {
                            existsParent.Description = access.Description;
                            await accessRepository.UpdateAsync(existsParent);
                        }
                        await ImportAsync(children, existsParent);
                    }
                    else
                    {
                        access.ParentId = parent?.Id;
                        var entity = await accessRepository.InsertAsync(access);
                        entity.Parent = parent;
                        allAccesses.Add(entity);
                        await ImportAsync(children, entity);
                    }
                }
            }

            var accessFilename = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, filename);
            if (File.Exists(accessFilename))
            {
                var json = File.ReadAllTextAsync(accessFilename).Result;
                var accesses = JsonSerializer.Deserialize<List<Access>>(json);
                ImportAsync(accesses, null).Wait();
            }
        }
        return Task.CompletedTask;
    }
}
