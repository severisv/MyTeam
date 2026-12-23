/// The database here is always an in-memory SQLite one. Nothing reads configuration files or user secrets.
module Server.Tests.ReadOnlyDatabaseTests

open System
open System.Linq
open Microsoft.Data.Sqlite
open Microsoft.EntityFrameworkCore
open Microsoft.EntityFrameworkCore.Diagnostics
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Logging.Abstractions
open MyTeam
open MyTeam.Models
open MyTeam.Models.Domain
open Xunit

type TestDatabase() =
    let connection = new SqliteConnection("Data Source=:memory:")

    let options () =
        DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)

    let unguarded () =
        new ApplicationDbContext(options().Options)

    do
        connection.Open()
        use db = unguarded ()
        db.Database.EnsureCreated() |> ignore

        db.Clubs.Add(Club(Id = Guid.NewGuid(), ClubIdentifier = "test", ShortName = "T", Name = "Original", Logo = "logo"))
        |> ignore

        db.SaveChanges() |> ignore

    /// A context set up the way Program.fs does it in read-only mode
    member _.Guarded() =
        new ApplicationDbContext(
            options().AddInterceptors(
                ReadOnlyDatabase.interceptors NullLogger.Instance
            )
                .Options
        )

    /// What is actually stored, read without any interceptors
    member _.Names() =
        use db = unguarded ()

        db
            .Clubs
            .AsNoTracking()
            .Select(fun c -> c.Name)
            .ToList()
        |> List.ofSeq

    interface IDisposable with
        member _.Dispose() = connection.Dispose()

let private newClub () =
    Club(Id = Guid.NewGuid(), ClubIdentifier = "new", ShortName = "N", Name = "Added", Logo = "logo")

[<Fact>]
let ``Queries work`` () =
    use database = new TestDatabase()
    use db = database.Guarded()

    Assert.Equal("Original", db.Clubs.Single().Name)
    Assert.Equal(1, db.Clubs.Count())
    Assert.True(db.Clubs.Any())

[<Fact>]
let ``Async queries work`` () =
    task {
        use database = new TestDatabase()
        use db = database.Guarded()

        let! clubs = db.Clubs.ToListAsync()
        let! count = db.Clubs.CountAsync()

        Assert.Equal(1, clubs.Count)
        Assert.Equal(1, count)
    }

[<Fact>]
let ``SaveChanges does not add`` () =
    use database = new TestDatabase()
    use db = database.Guarded()
    db.Clubs.Add(newClub ()) |> ignore

    Assert.Equal(0, db.SaveChanges())
    Assert.Equal<string list>([ "Original" ], database.Names())

[<Fact>]
let ``SaveChanges does not modify`` () =
    use database = new TestDatabase()
    use db = database.Guarded()
    db.Clubs.Single().Name <- "Changed"

    Assert.Equal(0, db.SaveChanges())
    Assert.Equal<string list>([ "Original" ], database.Names())

[<Fact>]
let ``SaveChanges does not delete`` () =
    use database = new TestDatabase()
    use db = database.Guarded()
    db.Clubs.Remove(db.Clubs.Single()) |> ignore

    Assert.Equal(0, db.SaveChanges())
    Assert.Equal<string list>([ "Original" ], database.Names())

[<Fact>]
let ``SaveChangesAsync does not add, modify or delete`` () =
    task {
        use database = new TestDatabase()

        use adding = database.Guarded()
        adding.Clubs.Add(newClub ()) |> ignore
        let! added = adding.SaveChangesAsync()

        use modifying = database.Guarded()
        modifying.Clubs.Single().Name <- "Changed"
        let! modified = modifying.SaveChangesAsync()

        use deleting = database.Guarded()

        deleting.Clubs.Remove(deleting.Clubs.Single())
        |> ignore

        let! deleted = deleting.SaveChangesAsync()

        Assert.Equal<int list>([ 0; 0; 0 ], [ added; modified; deleted ])
        Assert.Equal<string list>([ "Original" ], database.Names())
    }

[<Fact>]
let ``ExecuteDelete throws`` () =
    use database = new TestDatabase()
    use db = database.Guarded()

    Assert.Throws<InvalidOperationException>(fun () -> db.Clubs.ExecuteDelete() |> ignore)
    |> ignore

    Assert.Equal<string list>([ "Original" ], database.Names())

[<Fact>]
let ``ExecuteUpdate throws`` () =
    use database = new TestDatabase()
    use db = database.Guarded()

    Assert.Throws<InvalidOperationException> (fun () ->
        db.Clubs.ExecuteUpdate (fun setters ->
            setters.SetProperty((fun c -> c.Name), "Changed")
            |> ignore)
        |> ignore)
    |> ignore

    Assert.Equal<string list>([ "Original" ], database.Names())

[<Fact>]
let ``ExecuteSqlRaw throws`` () =
    use database = new TestDatabase()
    use db = database.Guarded()

    Assert.Throws<InvalidOperationException> (fun () ->
        db.Database.ExecuteSqlRaw("DELETE FROM Club")
        |> ignore)
    |> ignore

    Assert.Equal<string list>([ "Original" ], database.Names())

[<Fact>]
let ``Async bulk and raw commands throw`` () =
    task {
        use database = new TestDatabase()
        use db = database.Guarded()

        let! _ = Assert.ThrowsAsync<InvalidOperationException>(fun () -> db.Clubs.ExecuteDeleteAsync() :> Threading.Tasks.Task)

        let! _ =
            Assert.ThrowsAsync<InvalidOperationException> (fun () ->
                db.Database.ExecuteSqlRawAsync("DELETE FROM Club") :> Threading.Tasks.Task)

        Assert.Equal<string list>([ "Original" ], database.Names())
    }

/// Raw queries go through the reader hooks, which is how a write could hide in a "query"
[<Fact>]
let ``A write sent as a query is blocked`` () =
    task {
        use database = new TestDatabase()
        use db = database.Guarded()
        let sql = "DELETE FROM Club RETURNING Name AS Value"

        Assert.Throws<InvalidOperationException> (fun () ->
            db
                .Database
                .SqlQueryRaw<string>(sql)
                .AsEnumerable()
            |> Seq.toList
            |> ignore)
        |> ignore

        let! _ =
            Assert.ThrowsAsync<InvalidOperationException> (fun () ->
                db.Database.SqlQueryRaw<string>(sql).ToListAsync() :> Threading.Tasks.Task)

        Assert.Equal<string list>([ "Original" ], database.Names())
    }

[<Theory>]
[<InlineData("SELECT [c].[Id] FROM [Club] AS [c]")>]
[<InlineData("  select 1;")>]
[<InlineData("WITH x AS (SELECT 1 AS a) SELECT a FROM x")>]
[<InlineData("SELECT CASE WHEN EXISTS (SELECT 1 FROM [Club]) THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END")>]
[<InlineData("SELECT 'delete' AS a")>]
[<InlineData("SELECT N'it''s; DELETE FROM x' AS a")>]
[<InlineData("SELECT [delete], [a]]; DROP] FROM t")>]
[<InlineData("SELECT \"update\" FROM t")>]
[<InlineData("-- DELETE FROM x\nSELECT 1 -- DROP TABLE x")>]
[<InlineData("/* DELETE /* nested */ still a comment */ SELECT 1")>]
[<InlineData("SELECT IsDeleted, CreatedDate, Updated FROM t WHERE a = @delete")>]
let ``Plain reads are allowed`` (sql: string) =
    Assert.True(ReadOnlyDatabase.isReadOnlySql sql)

[<Theory>]
[<InlineData("")>]
[<InlineData("DELETE FROM t")>]
[<InlineData("UPDATE t SET a = 1")>]
[<InlineData("INSERT INTO t (a) OUTPUT INSERTED.a VALUES (1)")>]
[<InlineData("SET NOCOUNT ON; INSERT INTO t (a) OUTPUT INSERTED.a VALUES (1);")>]
[<InlineData("WITH x AS (SELECT * FROM t) DELETE FROM x")>]
[<InlineData("SELECT * INTO copy FROM t")>]
[<InlineData("SELECT 1; DELETE FROM t")>]
[<InlineData("SELECT 1; SELECT 2")>]
[<InlineData("SELECT 1 DELETE FROM t")>]
[<InlineData("SELECT 1DELETE FROM t")>]
[<InlineData("SELECT 1\nEXEC sp_who")>]
[<InlineData("SELECT 1 /* comment */ DROP TABLE t")>]
[<InlineData("SELECT '--' DELETE FROM t")>]
[<InlineData("SELECT '/*' DELETE FROM t --*/")>]
[<InlineData("SELECT 1 -- '\nDELETE FROM t --'")>]
[<InlineData("SELECT 1 --\r'\nDELETE FROM t --'")>]
[<InlineData("/* comment */ DELETE FROM t")>]
[<InlineData("SELECT 'unterminated")>]
[<InlineData("SELECT 1 /* unterminated")>]
[<InlineData("SELECT NEXT VALUE FOR dbo.sequence")>]
[<InlineData("SELECT 1 SHUTDOWN")>]
[<InlineData("(SELECT 1)")>]
[<InlineData("EXEC sp_who")>]
[<InlineData("sp_who")>]
[<InlineData("PRAGMA user_version = 1")>]
let ``Everything else is blocked`` (sql: string) =
    Assert.False(ReadOnlyDatabase.isReadOnlySql sql)

let private configurationWith (value: string option) =
    let builder = ConfigurationBuilder()

    value
    |> Option.iter (fun v ->
        builder.AddInMemoryCollection([ Collections.Generic.KeyValuePair("ReadOnly", v) ])
        |> ignore)

    builder.Build()

[<Fact>]
let ``Read-only is off unless configured`` () =
    Assert.False(ReadOnlyDatabase.isEnabled (configurationWith None))
    Assert.False(ReadOnlyDatabase.isEnabled (configurationWith (Some "false")))
    Assert.True(ReadOnlyDatabase.isEnabled (configurationWith (Some "True")))

[<Theory>]
[<InlineData("")>]
[<InlineData("1")>]
[<InlineData("yes")>]
[<InlineData("ture")>]
let ``An unparsable setting fails`` (value: string) =
    Assert.ThrowsAny<exn> (fun () ->
        ReadOnlyDatabase.isEnabled (configurationWith (Some value))
        |> ignore)
    |> ignore

/// EF Core rarely uses the scalar hooks, so all six are also called directly
[<Fact>]
let ``Every command hook blocks a write`` () =
    let interceptor = ReadOnlyDatabase.BlockWritesCommandInterceptor()
    use command = new SqliteCommand("DELETE FROM Club")
    let token = Threading.CancellationToken.None

    let hooks: (unit -> unit) list =
        [ fun () ->
              interceptor.ReaderExecuting(command, null, InterceptionResult<Data.Common.DbDataReader>())
              |> ignore
          fun () ->
              interceptor.ReaderExecutingAsync(command, null, InterceptionResult<Data.Common.DbDataReader>(), token)
              |> ignore
          fun () ->
              interceptor.ScalarExecuting(command, null, InterceptionResult<obj>())
              |> ignore
          fun () ->
              interceptor.ScalarExecutingAsync(command, null, InterceptionResult<obj>(), token)
              |> ignore
          fun () ->
              interceptor.NonQueryExecuting(command, null, InterceptionResult<int>())
              |> ignore
          fun () ->
              interceptor.NonQueryExecutingAsync(command, null, InterceptionResult<int>(), token)
              |> ignore ]

    for hook in hooks do
        Assert.Throws<InvalidOperationException>(hook)
        |> ignore

// Regression tests from the review of the guard

[<Theory>]
[<InlineData("SELECT 1EDELETE FROM Club")>]
[<InlineData("SELECT 1.eUPDATE Club SET Name='x'")>]
[<InlineData("SELECT 0xUPDATE Club SET Name='x'")>]
[<InlineData("SELECT 1eEXEC sp_who")>]
[<InlineData("SELECT 1eexec sp_who")>]
[<InlineData("SELECT .5eDELETE FROM Club")>]
[<InlineData("SELECT 0x1FUPDATETEXT t.c @p 0 0 'x'")>]
[<InlineData("SELECT $1eEXEC sp_who")>]
[<InlineData("SELECT 1e+EXEC sp_who")>]
let ``A keyword hidden behind a literal is blocked`` (sql: string) =
    Assert.False(ReadOnlyDatabase.isReadOnlySql sql)

[<Theory>]
[<InlineData("SELECT 1 ADD SENSITIVITY CLASSIFICATION TO dbo.t.c WITH (LABEL = 'x')")>]
[<InlineData("SELECT 1 ADD SIGNATURE TO dbo.p BY CERTIFICATE c")>]
[<InlineData("SELECT 1 ADD COUNTER SIGNATURE TO dbo.p BY CERTIFICATE c")>]
[<InlineData("SELECT 1 END CONVERSATION @h")>]
[<InlineData("SELECT 1 END /* x */ CONVERSATION @h")>]
[<InlineData("SELECT 1 CHECKPOINT")>]
[<InlineData("SELECT 1 SET CONTEXT_INFO 0x01")>]
[<InlineData("SELECT NEXT\001VALUE FOR s")>]
[<InlineData("SELECT NEXT\012VALUE FOR s")>]
[<InlineData("SELECT 1\031")>]
[<InlineData("SELECT '\001'")>]
let ``Other state changes and control characters are blocked`` (sql: string) =
    Assert.False(ReadOnlyDatabase.isReadOnlySql sql)

[<Theory>]
[<InlineData("SELECT 1.5E3, 1e-3, 1E+10, 1., .5, 0xAB12, 0x, $12.50 FROM [t]")>]
[<InlineData("SELECT 0xADD, 0x1ADD")>]
[<InlineData("SELECT [c0].[Id], t1.Name, t1.e2e FROM [Club] AS [c0], t1 WHERE [c0].[Id] = @__p_0")>]
[<InlineData("SELECT TOP(1) a1b FROM t2x WHERE c = @p1x")>]
[<InlineData("SELECT CASE WHEN 1 = 1 THEN 1 ELSE 0 END")>]
[<InlineData("SELECT CASE WHEN a = 1 THEN 2 END AS conversationId FROM t")>]
[<InlineData("SELECT DATEADD(day, 1, [c].[d]) FROM [c] ORDER BY [c].[d] OFFSET 1 ROWS FETCH NEXT 1 ROWS ONLY")>]
[<InlineData("SELECT [Set], [Add], [Checkpoint] FROM t")>]
[<InlineData("SELECT 1\r\nFROM\tt")>]
let ``Valid literals, identifiers and reads are still allowed`` (sql: string) =
    Assert.True(ReadOnlyDatabase.isReadOnlySql sql)

/// Later sources override earlier ones, the way user secrets override environment variables
let private configurationFrom (values: string list) =
    let builder = ConfigurationBuilder()

    for value in values do
        builder.AddInMemoryCollection([ Collections.Generic.KeyValuePair("ReadOnly", value) ])
        |> ignore

    builder.Build()

[<Theory>]
[<InlineData("true", "false")>]
[<InlineData("false", "true")>]
let ``Read-only wins if any source says true`` (first: string, second: string) =
    Assert.True(ReadOnlyDatabase.isEnabled (configurationFrom [ first; second ]))

[<Fact>]
let ``Read-only wins inside a chained configuration`` () =
    let configuration =
        ConfigurationBuilder()
            .AddConfiguration(configurationFrom [ "true"; "false" ])
            .Build()

    Assert.True(ReadOnlyDatabase.isEnabled configuration)

[<Theory>]
[<InlineData("true", "nope")>]
[<InlineData("nope", "true")>]
[<InlineData("nope", "false")>]
let ``An unparsable value in any source fails`` (first: string, second: string) =
    Assert.ThrowsAny<exn> (fun () ->
        ReadOnlyDatabase.isEnabled (configurationFrom [ first; second ])
        |> ignore)
    |> ignore

[<Fact>]
let ``A zero-width character does not split a forbidden phrase`` () =
    Assert.False(ReadOnlyDatabase.isReadOnlySql "SELECT NEXT\u200BVALUE FOR s")

[<Fact>]
let ``Command line arguments are refused`` () =
    ReadOnlyDatabase.ensureNoArguments [||]

    Assert.ThrowsAny<exn> (fun () ->
        ReadOnlyDatabase.ensureNoArguments [|
            "--ReadOnly=true"
        |])
    |> ignore

[<Theory>]
[<InlineData("SELECT 1 MOVE CONVERSATION @h TO @g")>]
[<InlineData("SELECT 1 BEGIN CONVERSATION TIMER (@h) TIMEOUT = 1")>]
[<InlineData("SELECT 1 BEGIN DIALOG @h FROM SERVICE a TO SERVICE 'b'")>]
let ``Other conversation statements are blocked`` (sql: string) =
    Assert.False(ReadOnlyDatabase.isReadOnlySql sql)
