using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using robert_brands_com.Repositories;
using robert_brands_com.Models;


namespace robert_brands_com.Pages.Wanderungen
{
    [AllowAnonymous]
    public class IndexModel : LoggedPageModel
    {
        const string ListName = "Wanderungen";
        const string CategoryListName = "WanderungenAuswahl";
        private ICosmosDBRepository<TrackItem> repository;
        private ICosmosDBRepository<ListCategory> categoryRepository;
        private ICosmosDBRepository<Article> articleRepository;
        public IEnumerable<TrackItem> Tracks { get; private set; }
        public TrackItem ReferencedTrack { get; private set; }
        public IEnumerable<ListCategory> Categories { get; private set; }
        public Dictionary<string, string> CategoriesDisplay { get; private set; }
        public Article OverviewArticle { get; private set; }
        public string ArticleKey { get; private set; }

        public IndexModel(ICosmosDBRepository<TrackItem> trackRepository, ICosmosDBRepository<ListCategory> categoryRepository, ICosmosDBRepository<Article> articleRepository, IActivityLog activityLog) : base(activityLog, "Wanderungen")
        {
            this.repository = trackRepository;
            this.categoryRepository = categoryRepository;
            this.articleRepository = articleRepository;
        }
        public async Task<IActionResult> OnGetAsync(string category = null, string permalink = null)
        {
            IEnumerable<TrackItem> documents;
            if (String.IsNullOrEmpty(category))
            {
                documents = await repository.GetDocuments(d => d.ListName == ListName);
                ArticleKey = "wanderungen";
                OverviewArticle = await articleRepository.GetDocumentByKey(ArticleKey);
                Tracks = documents.OrderByDescending(d => d.Date);
                this.ViewData["Title"] = ListName;
                this.ViewData["Description"] = "Wandern in der Eifel, im Bergischen Land, Siebengebirge, am Rhein und auf Reisen";
                await this.LogGetActivity();
            }
            else if (String.IsNullOrEmpty(permalink))
            {
                string categoryLower = category.ToLower();
                documents = await repository.GetDocuments(d => d.ListName == ListName && d.Category.ToLower() == categoryLower);
                ArticleKey = "wanderungen-" + categoryLower;
                OverviewArticle = await articleRepository.GetDocumentByKey(ArticleKey);
                if (null == OverviewArticle)
                {
                    OverviewArticle = await articleRepository.GetDocumentByKey("wanderungen");
                }
                Tracks = documents.OrderByDescending(d => d.Date);
                this.ViewData["Title"] = $"{ListName} - {category}";
                this.ViewData["Description"] = $"Wanderungen - {category}";
                await this.LogActivity(categoryLower);
            }
            else
            {
                string categoryLower = category.ToLower();
                string permaLinkLower = permalink.ToLower();
                ReferencedTrack = (await repository.GetDocuments(d => d.ListName == ListName && d.Category.ToLower() == categoryLower && d.UrlTitle == permaLinkLower)).OrderByDescending(d => d.Date).FirstOrDefault();
                if (ReferencedTrack == null)
                {
                    return new NotFoundResult();
                }
                this.ViewData["Title"] = ReferencedTrack.Title;
                this.ViewData["Description"] = "Die Beschreibung zur Wanderung.";
                await this.LogActivity($"{categoryLower}/{permaLinkLower}");
            }
            Categories = await categoryRepository.GetDocuments(d => d.ListName == CategoryListName);
            CategoriesDisplay = Categories.ToDictionary(t => t.Category, t => t.CategoryDisplay ?? t.Category);
            if (null != Tracks)
            {
                foreach (TrackItem track in Tracks)
                {
                    if (CategoriesDisplay.ContainsKey(track.Category))
                    {
                        track.CategoryDisplay = CategoriesDisplay[track.Category];
                    }
                    else
                    {
                        track.CategoryDisplay = track.Category;
                    }
                }
            }
            return Page();
        }
        public async Task<IActionResult> OnPostDeleteLinkAsync(string documentid)
        {
            if (!User.IsInRole(KnownRoles.Admin))
                return Forbid();
            await repository.DeleteDocumentAsync(documentid);
            ViewData["Message"] = "Eintrag gelöscht";

            return RedirectToPage();
        }
    }
}
