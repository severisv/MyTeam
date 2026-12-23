// Tells the user that something was not saved, and why
module Client.Components.SaveStatus

open Fable.React
open Fable.React.Props
open Shared.Components.Base
open Client.Util

let reason (message: string) =
    fragment [] [
        str message
        // A new tab, so that what has been typed stays here
        if message = SaveError.loggedOut then
            a [ Class "save-error__login"
                Href "/konto/innlogging"
                Target "_blank" ] [
                str "Logg inn i ny fane"
            ]
    ]

let private action (label: string) (onClick: unit -> unit) =
    button [ Type "button"
             Class "link save-error__action"
             OnClick(fun _ -> onClick ()) ] [
        str label
    ]

/// Under a field
let fieldError (className: string) (retry: (unit -> unit) option) (error: string option) =
    match error with
    | None -> empty
    | Some message ->
        span [ Class $"save-error {className}"
               Role "alert" ] [
            str "Ikke lagret. "
            reason message
            match retry with
            | Some retry -> action "Prøv igjen" retry
            | None -> ()
        ]

/// Stays at the bottom of the screen, for changes that are not tied to one field
let banner (subject: string option) (message: string) (actionLabel: string) (onAction: unit -> unit) =
    div [ Class "save-banner"
          Role "alert" ] [
        span [] [
            str (
                match subject with
                | Some subject -> $"Ikke lagret ({subject}). "
                | None -> "Ikke lagret. "
            )
            reason message
        ]
        action actionLabel onAction
    ]
