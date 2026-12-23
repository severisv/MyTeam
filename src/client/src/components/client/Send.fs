module Client.Components.Send

open Browser
open Fable.React
open Fable.React.Props
open Fetch
open Shared.Components
open Shared
open Shared.Components.Base
open Client.Util
open Shared.Util
open Shared.Util.ReactHelpers

type Endpoint<'a> =
    | Put of string * (unit -> string) option
    | Post of string * (unit -> string) option
    | Delete of string

type SendState =
    | Default
    | Submitted
    | Sending
    | Error of string

type SendError =
    | Exception of string
    | ValidationError of ValidationError list
        
type ReactComponent = IHTMLProp list -> ReactElement list -> ReactElement

type SendProps<'a> =
    { IsSent : bool option
      SentClass: string option
      Spinner: ReactElement list option
      SentIndicator: ReactElement list option
      SendElement : ReactComponent * IHTMLProp list * ReactElement list
      SentElement : ReactComponent * IHTMLProp list * ReactElement list
      Endpoint : Endpoint<'a>
      IsDisabled : bool
      OnError : (SendError -> unit) option
      OnSubmit : (string -> unit) option }
   

let defaultButton size buttonStyle attr content = btn ([ buttonStyle; size ] @ attr) content


let internal handleClick props setState _ =
    setState (fun _ _ -> Sending)

    let fail message sendError =
        setState (fun _ _ -> Error message)
        props.OnError |> Option.iter (fun onError -> onError sendError)

    promise {
        // GlobalFetch resolves for every status, so this is only rejected without a connection
        let! response =
            (match props.Endpoint with
             | Post(url, payload) ->
                 Http.send HttpMethod.POST url (payload |> Option.defaultValue (fun () -> "{}")) []
             | Put(url, payload) -> Http.send HttpMethod.PUT url (payload |> Option.defaultValue (fun () -> "")) []
             | Delete url -> GlobalFetch.fetch (RequestInfo.Url url, requestProps [ Method HttpMethod.DELETE ]))
            |> Promise.result

        match response with
        | Result.Error e ->
            Dom.console.error (sprintf "%O" e)
            fail SaveError.noConnection (Exception SaveError.noConnection)

        | Result.Ok res when SaveError.isLoginRedirect res.Redirected res.Url ->
            fail SaveError.loggedOut (Exception SaveError.loggedOut)

        | Result.Ok res when not res.Ok ->
            Dom.console.error (sprintf "Received %i from server: %s" res.Status res.StatusText)
            let! body = res.text ()
            let message = SaveError.describe res.Status body

            match (res.Status, SaveError.validationErrors body, props.OnError) with
            | (400, (_ :: _ as errors), Some onError) ->
                setState (fun _ _ -> Default)
                onError (ValidationError errors)
            | _ -> fail message (Exception message)

        | Result.Ok res ->
            match props.OnSubmit with
            | Some onSubmit ->
                let! result = res.text()
                onSubmit result
                setState (fun state props -> Default)
            | None -> setState (fun state props -> Submitted)
    }
    |> Promise.catch (fun e ->
           Dom.console.error (sprintf "%O" e)
           fail SaveError.unknown (Exception SaveError.unknown))
    |> Promise.start


// The warning icon, with the reason beside it unless the caller shows the reason itself
let errorMessage showText (message: string) =
    span [ Class "send-error"
           Role "alert" ] [
        Labels.error
        (if showText then
             span [ Class "send-error__text" ] [ str message ]
         else
             empty)
    ]


let sendElement getProps =
    let props =  getProps { IsSent = None
                            SentIndicator = Some [Icons.checkCircle; whitespace]
                            SentClass = Some "disabled"
                            Spinner = Some [Icons.spinner]
                            Endpoint = Post("", None)
                            IsDisabled = false
                            OnError = None
                            OnSubmit = None
                            SendElement = btn, [Primary;Lg], []
                            SentElement = btn, [Success;Lg], []}
    
    let sendElement, sendAttr, sendChildren = props.SendElement
    let sentElement, sentAttr, sentChildren = props.SentElement
    
    komponent<SendProps<'a>, SendState>
        props
        Default
        None
        (fun (props, state, setState) ->
            
            let handleClick = handleClick props setState
            
            let state =
                match (state, props.IsSent) with
                | (Default, Some true) -> Submitted
                | (Submitted, Some false) -> Submitted
                | _ -> state
                    
            match state with
            | Submitted ->
                    sentElement (Html.mergeClasses [Class (props.SentClass |> Option.defaultValue "")] sentAttr)
                                ((props.SentIndicator |> Option.defaultValue [empty]) @ sentChildren)
            | Sending -> sendElement ([Class "disabled" ] @ sendAttr) (props.Spinner |> Option.defaultValue sendChildren)
            | Error message ->
                let attributes =
                    if props.IsDisabled then
                        Html.mergeClasses [ Class "disabled" ] sendAttr
                    else
                        Html.mergeClasses [ OnClick handleClick ] sendAttr

                fragment [] [ sendElement attributes sendChildren
                              errorMessage props.OnError.IsNone message ]
            | Default when props.IsDisabled -> sendElement (Html.mergeClasses [Class "disabled" ] sendAttr) sendChildren
            | Default -> sendElement (Html.mergeClasses [OnClick handleClick ] sendAttr) sendChildren)
        
