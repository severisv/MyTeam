// Giraffe 7 removed its built-in Newtonsoft.Json serializer. This is the one from Giraffe 6.4.0 (Apache-2.0),
// kept under the same name so that the API's JSON format doesn't change.
namespace Giraffe

[<RequireQualifiedAccess>]
module NewtonsoftJson =
    open System.IO
    open System.Text
    open System.Threading.Tasks
    open Newtonsoft.Json

    type Serializer(settings: JsonSerializerSettings) =
        let serializer = JsonSerializer.Create settings

        interface Json.ISerializer with
            member _.SerializeToString(x: 'T) =
                JsonConvert.SerializeObject(x, settings)

            member _.SerializeToBytes(x: 'T) =
                JsonConvert.SerializeObject(x, settings) |> Encoding.UTF8.GetBytes

            member _.SerializeToStreamAsync (x: 'T) (stream: Stream) =
                task {
                    use memoryStream = new MemoryStream()
                    use streamWriter = new StreamWriter(memoryStream, UTF8Encoding(false))
                    use jsonTextWriter = new JsonTextWriter(streamWriter)
                    serializer.Serialize(jsonTextWriter, x)
                    jsonTextWriter.Flush()
                    memoryStream.Seek(0L, SeekOrigin.Begin) |> ignore
                    do! memoryStream.CopyToAsync(stream, 65536)
                }
                :> Task

            member _.Deserialize<'T>(json: string) =
                JsonConvert.DeserializeObject<'T>(json, settings)

            member _.Deserialize<'T>(bytes: byte array) =
                JsonConvert.DeserializeObject<'T>(Encoding.UTF8.GetString bytes, settings)

            member _.DeserializeAsync<'T>(stream: Stream) =
                task {
                    use memoryStream = new MemoryStream()
                    do! stream.CopyToAsync(memoryStream)
                    memoryStream.Seek(0L, SeekOrigin.Begin) |> ignore
                    use streamReader = new StreamReader(memoryStream)
                    use jsonTextReader = new JsonTextReader(streamReader)
                    return serializer.Deserialize<'T>(jsonTextReader)
                }
