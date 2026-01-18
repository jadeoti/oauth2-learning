using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Net.Http.Headers;

namespace ClientAppA.Pages;

public class IndexModel : PageModel
{
    private readonly IHttpClientFactory _httpClientFactory;

    public IndexModel(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    public bool IsAuthenticated { get; private set; }
    public string? Scope { get; private set; }
    public string? ProfileJson { get; private set; }

    public async Task OnGet()
    {
        var token = HttpContext.Session.GetString("access_token");
        Scope = HttpContext.Session.GetString("access_scope");
        IsAuthenticated = !string.IsNullOrWhiteSpace(token);

        if (!IsAuthenticated)
        {
            return;
        }

        var profileClient = _httpClientFactory.CreateClient("profile");
        profileClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        try
        {
            var resp = await profileClient.GetAsync("/profile/me");
            ProfileJson = await resp.Content.ReadAsStringAsync();
        }
        catch (HttpRequestException ex)
        {
            ProfileJson = $"Failed to call ProfileService: {ex.Message}";
        }
    }
}
