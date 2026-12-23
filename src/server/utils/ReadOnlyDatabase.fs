/// Opt-in read-only mode (`ReadOnly=true`), for running the site against a database that must not change.
/// Everything here fails closed: what isn't recognised as a plain read is blocked.
module MyTeam.ReadOnlyDatabase

open System
open System.Data
open System.Data.Common
open System.Text
open System.Text.RegularExpressions
open System.Threading.Tasks
open Microsoft.EntityFrameworkCore.Diagnostics
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Logging

/// The ReadOnly value of every source, including the ones a later source overrides
let rec private settingValues (configuration: IConfiguration) : string list =
    match configuration with
    | :? IConfigurationRoot as root ->
        [ for provider in root.Providers do
              match provider with
              | :? ChainedConfigurationProvider as chained -> yield! settingValues chained.Configuration
              | _ ->
                  match provider.TryGet "ReadOnly" with
                  | true, value -> yield value
                  | _ -> () ]
    | _ -> [ configuration.["ReadOnly"] ]

/// True if any source says "true", so that for example a user secret can't switch off what a launch profile switched on.
/// Missing means false. Anything that isn't "true" or "false" stops startup, so a typo can't silently enable writes.
let isEnabled (configuration: IConfiguration) =
    settingValues configuration
    |> List.filter (isNull >> not)
    |> List.map (fun value ->
        match Boolean.TryParse value with
        | true, enabled -> enabled
        | _ -> failwithf "Invalid value for the ReadOnly setting: '%s'. Use 'true' or 'false'." value)
    |> List.contains true

/// Command line arguments aren't read, so `--ReadOnly=true` would otherwise start the site read-write
let ensureNoArguments (argv: string []) =
    if argv.Length > 0 then
        failwith
            "Command line arguments aren't supported and would be ignored. For read-only mode, set the ReadOnly environment variable or use the server-readonly launch profile."

/// Replaces comments, string literals and quoted identifiers with a space.
/// Returns None if the text can't be read unambiguously.
let private stripSql (sql: string) =
    let result = StringBuilder()
    let length = sql.Length
    let charAt i = if i < length then sql.[i] else '\000'

    // Index after the closing delimiter, where a doubled delimiter is an escaped one
    let rec skipQuoted (close: char) i =
        if i >= length then
            None
        elif sql.[i] <> close then
            skipQuoted close (i + 1)
        elif charAt (i + 1) = close then
            skipQuoted close (i + 2)
        else
            Some(i + 1)

    // SQL Server block comments nest
    let rec skipBlockComment depth i =
        if i >= length then
            None
        elif sql.[i] = '*' && charAt (i + 1) = '/' then
            if depth = 1 then
                Some(i + 2)
            else
                skipBlockComment (depth - 1) (i + 2)
        elif sql.[i] = '/' && charAt (i + 1) = '*' then
            skipBlockComment (depth + 1) (i + 2)
        else
            skipBlockComment depth (i + 1)

    let rec skipLineComment i =
        if i >= length || sql.[i] = '\r' || sql.[i] = '\n' then
            i
        else
            skipLineComment (i + 1)

    let rec scan i =
        let skipTo next =
            match next with
            | Some next ->
                result.Append(' ') |> ignore
                scan next
            | None -> None

        if i >= length then
            Some(result.ToString())
        else
            match sql.[i] with
            | '\'' -> skipTo (skipQuoted '\'' (i + 1))
            | '"' -> skipTo (skipQuoted '"' (i + 1))
            | '[' -> skipTo (skipQuoted ']' (i + 1))
            | '-' when charAt (i + 1) = '-' -> skipTo (Some(skipLineComment (i + 2)))
            | '/' when charAt (i + 1) = '*' -> skipTo (skipBlockComment 1 (i + 2))
            | c ->
                result.Append(c) |> ignore
                scan (i + 1)

    let hasControlCharacter =
        sql
        |> Seq.exists (fun c ->
            Char.IsControl c
            && c <> '\t'
            && c <> '\r'
            && c <> '\n')

    // A lone carriage return may or may not end a line comment, so don't guess
    if
        hasControlCharacter
        || Regex.IsMatch(sql, "\r(?!\n)")
    then
        None
    else
        scan 0

// Numbers, money and binary literals. The group is atomic, so a literal can't be shortened to make a match.
let private literal =
    Regex(
        @"(?<![\p{L}\p{M}\p{N}_@#])(?>0[xX][0-9a-fA-F]*|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?)",
        RegexOptions.CultureInvariant
    )

// SQL Server ends a literal where it stops being valid, so "SELECT 1eEXEC x" runs x. Don't guess where that is.
let private literalRunsIntoWord =
    Regex(literal.ToString() + @"(?=[\p{L}\p{M}_])", RegexOptions.CultureInvariant)

// Digits don't count as part of a preceding word: SQL Server reads "SELECT 1DELETE FROM x" as two statements.
let private forbidden =
    Regex(
        @"(?<![\p{L}_@])("
        + "INSERT|UPDATE|DELETE|MERGE|INTO|EXEC|EXECUTE|DROP|ALTER|CREATE|TRUNCATE|GRANT|REVOKE|DENY|BACKUP|RESTORE|DBCC"
        // Other statements and functions that change state, which can follow a SELECT in the same batch
        + "|UPDATETEXT|WRITETEXT|ENABLE|DISABLE|SEND|RECEIVE|KILL|SHUTDOWN|RECONFIGURE|OPENQUERY|OPENROWSET|OPENDATASOURCE"
        + @"|ADD|SET|CHECKPOINT|(END|MOVE|BEGIN|GET)[\s\p{Cf}]+CONVERSATION|BEGIN[\s\p{Cf}]+DIALOG|NEXT[\s\p{Cf}]+VALUE[\s\p{Cf}]+FOR"
        + @")(?![\p{L}\p{N}_])",
        RegexOptions.IgnoreCase
        ||| RegexOptions.CultureInvariant
    )

let private startsAsRead =
    Regex(
        @"^\s*(SELECT|WITH)(?![\p{L}\p{N}_])",
        RegexOptions.IgnoreCase
        ||| RegexOptions.CultureInvariant
    )

/// True only for a single SELECT or WITH statement without any keyword that can change data or schema
let isReadOnlySql (sql: string) =
    if isNull sql then
        false
    else
        match stripSql sql with
        | None -> false
        | Some stripped ->
            let statement = stripped.TrimEnd([| ' '; '\t'; '\r'; '\n'; ';' |])

            startsAsRead.IsMatch statement
            && not (statement.Contains ";")
            && not (literalRunsIntoWord.IsMatch statement)
            // Literals are removed first, so that for example 0x1ADD isn't taken for the keyword ADD
            && not (forbidden.IsMatch(literal.Replace(statement, " ")))

/// Turns SaveChanges into a no-op, so pages that save something on the way still render
type SuppressSaveChangesInterceptor(logger: ILogger) =
    inherit SaveChangesInterceptor()

    let suppress (eventData: DbContextEventData) =
        // Only type names and states are logged, never values
        let changes =
            match eventData.Context with
            | null -> ""
            | context ->
                context.ChangeTracker.Entries()
                |> Seq.filter (fun e ->
                    e.State
                    <> Microsoft.EntityFrameworkCore.EntityState.Unchanged)
                |> Seq.countBy (fun e -> e.Metadata.ClrType.Name, string e.State)
                |> Seq.map (fun ((name, state), count) -> sprintf "%s %s (%i)" name state count)
                |> String.concat ", "

        logger.LogWarning("Read-only mode: SaveChanges suppressed. Changes: {Changes}", changes)
        InterceptionResult<int>.SuppressWithResult 0

    override _.SavingChanges(eventData, _) = suppress eventData

    override _.SavingChangesAsync(eventData, _, _) =
        ValueTask<InterceptionResult<int>>(suppress eventData)

/// Blocks every command that isn't a plain read, including ExecuteDelete, ExecuteUpdate and raw SQL
type BlockWritesCommandInterceptor() =
    inherit DbCommandInterceptor()

    let block () =
        raise (InvalidOperationException "Read-only mode: the database command was blocked because it isn't a plain read.")

    let ensureRead (command: DbCommand) =
        if
            command.CommandType <> CommandType.Text
            || not (isReadOnlySql command.CommandText)
        then
            block ()

    override _.ReaderExecuting(command, _, result) =
        ensureRead command
        result

    override _.ReaderExecutingAsync(command, _, result, _) =
        ensureRead command
        ValueTask<InterceptionResult<DbDataReader>>(result)

    override _.ScalarExecuting(command, _, result) =
        ensureRead command
        result

    override _.ScalarExecutingAsync(command, _, result, _) =
        ensureRead command
        ValueTask<InterceptionResult<obj>>(result)

    override _.NonQueryExecuting(_, _, _) : InterceptionResult<int> = block ()

    override _.NonQueryExecutingAsync(_, _, _, _) : ValueTask<InterceptionResult<int>> = block ()

let interceptors (logger: ILogger) : IInterceptor [] =
    [| SuppressSaveChangesInterceptor(logger)
       BlockWritesCommandInterceptor() |]
