namespace MyTeam

open Giraffe

type Database = MyTeam.Models.ApplicationDbContext

module Database =
    open Microsoft.EntityFrameworkCore

    /// Forgets unsaved changes, so that a later SaveChanges on the same context doesn't persist them
    let discardChanges (db: Database) =
        db.ChangeTracker.Entries()
        |> Seq.filter (fun e -> e.State <> EntityState.Unchanged)
        |> Seq.toList
        |> List.iter (fun e -> e.State <- EntityState.Detached)

[<AutoOpen>]
module DatabaseExtensions =
    type Microsoft.AspNetCore.Http.HttpContext with
        member ctx.Database = ctx.GetService<Database>()
                    
                    