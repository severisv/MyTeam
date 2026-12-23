// What to tell the user when a save fails
module Client.Util.SaveError

open Shared
open Thoth.Json

let noConnection =
    "Fikk ikke kontakt med serveren. Sjekk nettforbindelsen og prøv igjen."

let unknown = "Noe gikk galt. Prøv igjen."

// An expired session makes the server redirect to the login page, which answers 200
let loggedOut = "Du er logget ut. Logg inn på nytt og prøv igjen."

let isLoginRedirect (redirected: bool) (url: string) =
    redirected && url.Contains "/konto/innlogging"

// The server writes PascalCase to requests with the `json-mode: fable` header, and camelCase to others
let private validationError: Decoder<ValidationError> =
    let withFields (name: string) (errors: string) =
        Decode.map2
            (fun n e -> { Name = n; Errors = e })
            (Decode.field name Decode.string)
            (Decode.field errors (Decode.list Decode.string))

    Decode.oneOf [
        withFields "Name" "Errors"
        withFields "name" "errors"
    ]

let validationErrors (body: string) =
    match Decode.fromString (Decode.list validationError) body with
    | Ok errors -> errors
    | Error _ -> []

// Only validation messages are shown from the response. Other bodies can contain exception details.
let describe (status: int) (body: string) =
    match status with
    | 400 ->
        validationErrors body
        |> List.collect (fun e -> e.Errors)
        |> List.distinct
        |> function
            | [] -> "Kunne ikke lagre. Sjekk at feltene er riktig utfylt."
            | messages -> String.concat ". " messages
    | 401 -> loggedOut
    | 403 -> "Du har ikke tilgang til å gjøre dette."
    | 404 -> "Fant ikke det du prøvde å endre. Last siden på nytt."
    | status when status >= 500 -> "Noe gikk galt på serveren. Prøv igjen senere."
    | _ -> unknown
