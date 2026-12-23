module Client.Components.Modal

open Browser.Types
open Fable
open Fable.React
open Fable.React.Props
open Feliz
open Shared.Components.Links
open Shared.Components.Base
open Shared.Util

type State =
    { IsVisible : bool }

type Props =
    { OpenButton : (MouseEvent -> unit) -> React.ReactElement
      Content : (unit -> unit) -> React.ReactElement }

let openModal setState _ = setState (fun state props -> { state with IsVisible = true })
let closeModal setState _ = setState (fun state props -> { state with IsVisible = false })

#if FABLE_COMPILER
// Open dialogs, the topmost first. Only that one reacts to Escape.
let private openDialogs = System.Collections.Generic.List<int>()
let mutable private dialogCount = 0
#endif

[<ReactComponent>]
let private Dialog (close: unit -> unit) (content: React.ReactElement) =
    let window = React.useRef<Browser.Types.Element option> None

#if FABLE_COMPILER
    // Not useEffectOnce: Feliz 2.9 only runs its cleanup if the component rendered again before the effect ran
    React.useEffect (
        (fun () ->
            dialogCount <- dialogCount + 1
            let dialog = dialogCount
            openDialogs.Insert(0, dialog)
            let opener = Browser.Dom.document.activeElement :?> Browser.Types.HTMLElement

            window.current
            |> Option.iter (fun element -> (element :?> Browser.Types.HTMLElement).focus ())

            // Fields that use Escape themselves, such as an open date picker, call preventDefault
            let onKeyDown (e: Browser.Types.Event) =
                let e = e :?> Browser.Types.KeyboardEvent

                if e.key = "Escape"
                   && not e.defaultPrevented
                   && openDialogs.[0] = dialog then
                    e.preventDefault ()
                    close ()

            Browser.Dom.document.addEventListener ("keydown", onKeyDown)

            React.createDisposable (fun () ->
                Browser.Dom.document.removeEventListener ("keydown", onKeyDown)
                openDialogs.Remove dialog |> ignore

                if not (isNull (box opener)) then
                    opener.focus ())),
        [||]
    )
#endif

    div [ Class "modal-window"
          Role "dialog"
          HTMLAttr.Custom("aria-modal", "true")
          TabIndex -1
          Ref(fun element -> window.current <- Option.ofObj element) ] [
        closeButton [ OnClick(fun _ -> close ()) ]
        content
    ]

let modal props = 
    ReactHelpers.komponent<Props,State>
        props
        { IsVisible = false }
        None
        (fun (props, state, setState) ->                        
            fragment [] [ props.OpenButton <| openModal setState
                          (if state.IsVisible then 
                               div [ Class "modal" ] 
                                   [ div [ Class "modal-overlay"
                                           OnClick <| closeModal setState ] []                                 
                                     div [ Class "modal-wrapper" ] 
                                         [ Dialog
                                               (closeModal setState)
                                               (props.Content <| closeModal setState) ] ]
                           else empty) ]
        )
        