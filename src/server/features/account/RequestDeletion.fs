module MyTeam.Account.RequestDeletion

open MyTeam
open System
open System.Text
open System.Security.Cryptography
open Newtonsoft.Json
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Logging
open MyTeam.Views.LayoutComponents
open Giraffe.ViewEngine.HtmlElements
open Giraffe.ViewEngine.Attributes
open Shared.Domain
open Giraffe
open Giraffe.Core
open System.IO

let private decodeBase64Url (value: string) =
    let base64 = value.Replace('-', '+').Replace('_', '/')

    Convert.FromBase64String(base64.PadRight((base64.Length + 3) / 4 * 4, '='))

/// The user id in a Facebook signed_request ("signature.payload"), or None if it isn't signed with the app secret
let parseSignedRequest (appSecret: string) (signedRequest: string) =
    if String.IsNullOrEmpty appSecret then
        None
    else
        match signedRequest.Split('.') with
        | [| signature; payload |] ->
            use hmac = new HMACSHA256(Encoding.UTF8.GetBytes appSecret)
            let expected = hmac.ComputeHash(Encoding.UTF8.GetBytes payload)

            if CryptographicOperations.FixedTimeEquals(ReadOnlySpan<byte> expected, ReadOnlySpan<byte>(decodeBase64Url signature)) then
                let fbUser =
                    decodeBase64Url payload
                    |> Encoding.UTF8.GetString
                    |> JsonConvert.DeserializeObject<{| user_id: string |}>

                Option.ofObj fbUser.user_id
            else
                None
        | _ -> None

let requestDeletion: HttpHandler =
    fun next (ctx: HttpContext) ->

        let logger = Logger.get ctx.RequestServices


        let userId =
            try
                let signed_request =
                    ctx.Request.Form.["signed_request"] |> string

                let appSecret =
                    ctx.GetService<IConfiguration>().["Authentication:Facebook:AppSecret"]

                match parseSignedRequest appSecret signed_request with
                | Some id -> id
                | None -> failwith "Ugyldig signatur i signed_request"
            with
            | e ->
                logger.LogError(EventId(), e, "Klarte ikke parse signed_request")

                Guid.NewGuid() |> string

        logger.LogInformation(EventId(3), $"User {userId} requested deletion.")

        json
            {| url = $"{ctx.Request.Scheme}://{ctx.Request.Host}/konto/sletting/{userId}"
               confirmation_code = userId |}
            next
            ctx




let showStatus (club: Club) user userId (ctx: HttpContext) =

    let db = ctx.Database
    let (ClubId clubId) = club.Id

    let u =
        query {
            for m in db.Members do
                where (m.FacebookId = userId && m.ClubId = clubId)
                select (m.FirstName, m.LastName)
        }

        |> Seq.toList
        |> List.map (fun (firstName, lastName) ->

            {| FirstName = firstName
               LastName = lastName |})
        |> List.tryHead

    let name =
        u
        |> Option.map (fun u -> u.FirstName + " " + u.LastName)
        |> Option.defaultValue userId

    [ mtMain [] [

          div [ _class "mt-container" ] [
              p [ _class "text-bold" ] [
                  encodedText $"Delete status for user {name}"
              ]
              p [] [
                  encodedText
                      $"""Status: {u
                                   |> Option.map (fun _ -> "Pending")
                                   |> Option.defaultValue "Completed"}"""
              ]
          ]
      ] ]
    |> layout club user (fun o -> { o with Title = "Sletting" }) ctx
    |> OkResult
