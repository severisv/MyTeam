module Server.Authorization

open Giraffe
open MyTeam
open Shared.Domain.Members
open Server.Common


let accessDenied =
    fun next (ctx: HttpContext) ->
        // Scripts calling the API would follow a redirect to the login page and see it answer 200, as if it had worked
        (if not ctx.User.Identity.IsAuthenticated
            && ctx.Request.Path.StartsWithSegments(Microsoft.AspNetCore.Http.PathString "/api") then
             setStatusCode 401 >=> text "Ikke innlogget"
         elif not ctx.User.Identity.IsAuthenticated then
             redirectTo false
             <| sprintf "/konto/innlogging?returnUrl=%s" (System.Uri.EscapeDataString(Request.fullPath ctx))
         else
             setStatusCode 403
             >=> (Tenant.get ctx
                  |> function
                      | (Some club, user) ->
                          if Request.isJson ctx then
                              json [ "403 unauthorized" ]
                          else
                              Views.Error.unauthorized club user
                      | (None, _) -> text "Unauthorized"))
            next
            ctx


let mustBeInRole (user: Option<User>) (roles: Role list) =
    authorizeUser
        (fun __ ->
            match user with
            | Some u -> u.IsInRole roles
            | None -> false)
        accessDenied

let mustBeAuthenticated =
    fun next ctx -> requiresAuthentication accessDenied next ctx
