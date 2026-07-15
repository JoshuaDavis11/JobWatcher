using System;
using System.Collections.Generic;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace JobWatcher
{
    public class JobBoardClient
    {
        private HttpClient client = new();

        public JobBoardClient(HttpClient client)
        {
            this.client = client;
            client.DefaultRequestHeaders.Accept.Clear();
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            client.DefaultRequestHeaders.Add("User-Agent", "JobWatcher/1.0 Daily new job fetcher");
        }

        public async Task<List<SearchResultItem>> FetchJobBoardData()
        {

            string baseUrl = "https://au.gradconnection.com/api/campaignsearch/";
            string query = "?job_type=internships&disciplines=computer-science&location=sydney,AU,Cities";
            int offset = 0;
            List<SearchResultItem> allResults = new();
            while (true)
            {
                string url = $"{baseUrl}{query}&offset={offset}&limit=20";

                HttpResponseMessage responseMessage = await client.GetAsync(url);

                responseMessage.EnsureSuccessStatusCode();
                string json = await responseMessage.Content.ReadAsStringAsync();
                var results = JsonSerializer.Deserialize<List<SearchResultItem>>(json);
                if(results != null) allResults.AddRange(results);

                if (results is null || results.Count < 20) break;

                offset += 20;
                await Task.Delay(500); // Delay to avoid hitting the API too quickly

            }

            foreach(SearchResultItem item in allResults)
            {
                foreach (CampaignDto campaign in item.campaigns)
                {
                    Console.WriteLine($"Campaign Org: {item.organization.name}, Title: {campaign.title}, Closes {campaign.interval.end}");
                }
            }
            Console.WriteLine(allResults.Sum(i => i.campaigns?.Count ?? 0));
            return allResults;
        }
    }
}
