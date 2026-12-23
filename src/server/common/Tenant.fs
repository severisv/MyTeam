module Server.Common.Tenant

open MyTeam
open Shared
open Shared.Domain.Members
open Shared.Domain

type Get = HttpContext -> Option<Club> * Option<User>
type ClearUserCache = HttpContext -> ClubId -> UserId -> unit

let private clubKey club =
    let (ClubIdentifier club) = club
    "club-" + string club

let private memberKey clubId userId =
    let (ClubId clubId) = clubId
    let (UserId userId) = userId
    // Members without a login have no username
    "user-"
    + string clubId
    + (Strings.defaultValue userId).ToLower()

let get: Get =
    fun ctx ->
        let club =
            Some(ClubIdentifier "wamkam")
            |> Option.bind (fun clubId ->
                let clubQuery () = Clubs.get ctx clubId
                Cache.get ctx (clubKey clubId) clubQuery)

        let user =
            if ctx.User.Identity.IsAuthenticated then
                club
                |> Option.bind (fun club ->
                    let userId = (UserId ctx.User.Identity.Name)
                    let userQuery () = Users.get ctx club.Id userId

                    Cache.get ctx (memberKey club.Id userId) userQuery)
            else
                None

        (club, user)


let clearUserCache: ClearUserCache =
    fun ctx clubId userId -> Cache.clear ctx (memberKey clubId userId)
