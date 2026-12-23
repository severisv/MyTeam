module MyTeam.Request

open System
open System.Text.RegularExpressions
open MyTeam
open Shared

let isJson (ctx : HttpContext) =
    ctx.Request.Headers.TryGetValue("Accept")
    |> function 
    | (true, s) when s |> Seq.exists (fun s -> s = "application/json") -> true
    | _ -> false

let fullPath (ctx : HttpContext) =
    (string ctx.Request.Path) + (string ctx.Request.QueryString)

/// What is safe to log about a request. No other headers (cookies, Authorization, IP addresses)
/// and no query strings, which can hold e-mail addresses and reset codes.
let describe (ctx: HttpContext) =
    let referer = string ctx.Request.Headers.["Referer"]

    sprintf
        "%s %s. User-Agent: %s. Referer: %s"
        ctx.Request.Method
        (string ctx.Request.Path)
        (string ctx.Request.Headers.["User-Agent"])
        (referer.Split('?', '#').[0])

/// True for a path on this site. Rejects absolute and protocol-relative URLs ("//x", "/\x"),
/// and control characters, which browsers strip before reading the URL.
let isLocalUrl (url: string) =
    not (String.IsNullOrEmpty url)
    && url.[0] = '/'
    && (url.Length = 1 || (url.[1] <> '/' && url.[1] <> '\\'))
    && not (url |> Seq.exists (fun c -> Char.IsControl c))

/// The returnUrl query parameter, if it is safe to redirect to
let returnUrl (ctx: HttpContext) =
    match ctx.Request.Query.["returnUrl"] |> string with
    | url when isLocalUrl url ->
        // Response headers must be ASCII
        Some(Regex.Replace(url, @"[^\x00-\x7F]+", (fun (m: Match) -> Uri.EscapeDataString m.Value)))
    | _ -> None

/// "?returnurl=..." with the value encoded, or nothing
let returnUrlQuery (url: string option) =
    url
    |> Option.map (Uri.EscapeDataString >> sprintf "?returnurl=%s")
    |> Option.defaultValue ""
