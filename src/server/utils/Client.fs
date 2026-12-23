module MyTeam.Client

open Giraffe.ViewEngine
open MyTeam
open Shared
open Shared.Util

let propsVariableName = ReactHelpers.propsVariableName

let comp comp model =
    span [ attr ReactHelpers.componentDataAttribute (model |> Json.fableSerialize) ] [
        rawText
        <| Fable.ReactServer.renderToString (comp model)
    ]

/// Escapes a string for a single-quoted JavaScript literal inside a <script> element.
/// The literal evaluates to exactly the input.
let escapeForScript (value: string) =
    value
    |> Strings.replace "\\" "\\\\"
    |> Strings.replace "'" "\\'"
    |> Strings.replace "\n" "\\n"
    |> Strings.replace "\r" "\\r"
    // "</script>" in the data would otherwise end the element
    |> Strings.replace "<" "\\u003c"
    |> Strings.replace "\u2028" "\\u2028"
    |> Strings.replace "\u2029" "\\u2029"

let private scriptJson model =
    model |> Json.fableSerialize |> escapeForScript

let clientView id model =
    let json = scriptJson model

    div [ _id id ] [
        script [] [
            rawText
                $"""
                var {propsVariableName id} = '{json}';
                """
        ]
    ]



let internal renderIsomorphic containerId comp model =
    [ script [] [
          rawText (
              sprintf
                  """
                    var %s = '%s'
                    """
                  (propsVariableName containerId)
                  (scriptJson model)
          )
      ]

      div [ _id containerId ] [
          rawText <| Fable.ReactServer.renderToString comp
      ] ]
    |> RenderView.AsString.htmlNodes
    |> rawText



let isomorphicViewOld containerId comp model =
    renderIsomorphic containerId ((comp model [])) model

let isomorphicView containerId comp model =
    renderIsomorphic containerId (comp model) model
