using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Authorization;
using robert_brands_com.Models;
using robert_brands_com.Repositories;
using System.Collections.Immutable;

namespace robert_brands_com.Pages.Blog
{
    [AllowAnonymous]
    public class ArtikelModel : LoggedPageModel
    {
        const string Blog = "Blog";
        private ICosmosDBRepository<Article> repository;
        public Article ReferencedArticle { get; set; }

        public ArtikelModel(ICosmosDBRepository<Article> articleRepository, IActivityLog activityLog) : base(activityLog, "Blog")
        {
            repository = articleRepository;
        }
        public async Task<IActionResult> OnGetAsync(string permalink = null)
        {
            if (String.IsNullOrEmpty(permalink))
            {
                return new NotFoundResult();
            }
            ReferencedArticle = (await repository.GetDocuments(d => d.ListName == Blog && d.UrlTitle == permalink.ToLower())).OrderByDescending(d => d.Date).FirstOrDefault();
            if (ReferencedArticle == null)
            {
                return new NotFoundResult();
            }
            this.ViewData["Keywords"] = this.ReferencedArticle.Tags;
            this.ViewData["Description"] = String.IsNullOrEmpty(ReferencedArticle.PlainSummary) ? ReferencedArticle.Title : ReferencedArticle.PlainSummary;
            this.ViewData["Title"] = ReferencedArticle.Title;
            if (!String.IsNullOrEmpty(ReferencedArticle.ImageLink))
            {
                this.ViewData["Image"] = ReferencedArticle.ImageLink;
            }
            await this.LogActivity(permalink);
            return Page();
        }
        public async Task<IActionResult> OnGetShowArticleAsync(string documentid)
        {
            if (String.IsNullOrEmpty(documentid))
            {
                return new NotFoundResult();
            }
            ReferencedArticle = await repository.GetDocument(documentid);
            if (ReferencedArticle == null)
            {
                return new NotFoundResult();
            }
            this.ViewData["Keywords"] = this.ReferencedArticle.Tags;
            this.ViewData["Description"] = String.IsNullOrEmpty(ReferencedArticle.PlainSummary) ? ReferencedArticle.Title : ReferencedArticle.PlainSummary;
            this.ViewData["Title"] = ReferencedArticle.Title;
            await this.LogActivity(ReferencedArticle.UrlTitle ?? ReferencedArticle.Title);
            return Page();
        }
    }
}