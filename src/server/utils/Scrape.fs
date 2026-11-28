module MyTeam.Scrape

open System.Net.Http
open System.Text.RegularExpressions

let private client = new HttpClient()

/// Downloads a page and removes <script> blocks. fotball.no embeds inline scripts containing `<`
/// (e.g. `a<n.length`) which makes the FSharp.Data HTML parser swallow the rest of the page.
let fetchHtml (url: string) : string =
    let raw = client.GetStringAsync(url).GetAwaiter().GetResult()

    Regex.Replace(raw, @"<script\b[^>]*>.*?</script\s*>", "", RegexOptions.Singleline ||| RegexOptions.IgnoreCase)
