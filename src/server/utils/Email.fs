namespace Services.Utils

open System
open System.Net.Http
open System.Text
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Logging
open Microsoft.Extensions.DependencyInjection
open Newtonsoft.Json
open MyTeam



module Email =

    [<JsonObject(NamingStrategyType = typeof<Newtonsoft.Json.Serialization.CamelCaseNamingStrategy>)>]
    type ResendEmailRequest = {
        [<JsonProperty("from")>]
        From: string
        [<JsonProperty("to")>]
        To: string list
        [<JsonProperty("subject")>]
        Subject: string
        [<JsonProperty("html")>]
        Html: string
    }

    // Never log the address or the body: the body can hold a password reset link
    let private deliver (serviceProvider: IServiceProvider) (emailAddress: string) subject message =
        task {
            let apiKey =
                serviceProvider.GetService<IConfiguration>().["Integration:Resend:Key"]
            
            let logger = Logger.get serviceProvider
            let httpClientFactory = serviceProvider.GetService<IHttpClientFactory>()
            let httpClient = httpClientFactory.CreateClient()

            // Prepare Resend API request
            let emailRequest = {
                From = "Wam-Kam FK <post@wamkam.no>"
                To = [emailAddress]
                Subject = subject
                Html = message
            }

            let json = JsonConvert.SerializeObject(emailRequest)
            let content = new StringContent(json, Encoding.UTF8, "application/json")

            // Set up HTTP client headers for Resend
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}")
            httpClient.DefaultRequestHeaders.Add("User-Agent", "MyTeam/1.0")

            // Send email via Resend API
            let! response = httpClient.PostAsync("https://api.resend.com/emails", content)
            // The response is left out too, since Resend's error messages can quote the address
            if not response.IsSuccessStatusCode then
                failwithf "Feil ved sending av e-post: (%i %O)" (int response.StatusCode) response.StatusCode

            logger.LogInformation("Email sent. Subject: {Subject}. Status: {Status}", box subject, box (int response.StatusCode))
        }

    let send (serviceProvider: IServiceProvider) (emailAddress: string) subject message =
        if ReadOnlyDatabase.isEnabled (serviceProvider.GetService<IConfiguration>()) then
            let logger = Logger.get serviceProvider
            logger.LogWarning("Read-only mode: email not sent. Subject: {Subject}", box subject)
            System.Threading.Tasks.Task.FromResult(())
        else
            deliver serviceProvider (emailAddress.Trim()) subject message


type EmailSender(serviceProvider) =
    member x.SendEmailAsync(email, subject, message) =
        Email.send serviceProvider email subject message
