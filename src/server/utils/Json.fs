namespace MyTeam

open Thoth.Json.Net

module Json =
    open Shared

    let fableSerialize obj = Encode.Auto.toString (obj)

    let fableDeserialize<'t> = Decode.Auto.fromString<'t>
