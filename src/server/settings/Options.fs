namespace MyTeam


[<CLIMutable>]
type FacebookOptions = {
  AppId: string
}

type CloudinarySettings() =
    member val ApiKey = Unchecked.defaultof<string> with get, set
    member val ApiSecret = Unchecked.defaultof<string> with get, set
    member val CloudName = Unchecked.defaultof<string> with get, set
    member val DefaultMember = Unchecked.defaultof<string> with get, set
    member val DefaultArticle = Unchecked.defaultof<string> with get, set

type AssetHashes() =
    member val FableJs = Unchecked.defaultof<string> with get, set
    member val MainJs = Unchecked.defaultof<string> with get, set
    member val LibJs = Unchecked.defaultof<string> with get, set
    member val MainCss = Unchecked.defaultof<string> with get, set
