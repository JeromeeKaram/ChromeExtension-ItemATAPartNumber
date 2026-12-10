using ChromeExtItemATAPartNumber.Models;
using HtmlAgilityPack;
using Microsoft.Ajax.Utilities;
using OfficeOpenXml;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Mvc;
using System.Windows.Documents;
using System.Xml.Linq;

namespace ChromeExtItemATAPartNumber.Controllers
{
    public class ItemATAPartNumberController : Controller
    {
        public const string EIPD_PAGE = "PW1000G-77445-16995-00.html";

        // GET: ModuleID
        public ActionResult Index()
        {
            return View();
        }

        // GET: ModuleID/Details/5
        public ActionResult Details(int id)
        {
            return View();
        }

        // GET: ModuleID/Create
        public ActionResult Create()
        {
            return View();
        }

        // POST: ModuleID/Create
        [HttpPost]
        public ActionResult Create(FormCollection collection)
        {
            try
            {
                // TODO: Add insert logic here

                return RedirectToAction("Index");
            }
            catch
            {
                return View();
            }
        }

        // GET: ModuleID/Edit/5
        public ActionResult Edit(int id)
        {
            return View();
        }

        // POST: ModuleID/Edit/5
        [HttpPost]
        public ActionResult Edit(int id, FormCollection collection)
        {
            try
            {
                // TODO: Add update logic here

                return RedirectToAction("Index");
            }
            catch
            {
                return View();
            }
        }

        // GET: ModuleID/Delete/5
        public ActionResult Delete(int id)
        {
            return View();
        }

        // POST: ModuleID/Delete/5
        [HttpPost]
        public ActionResult Delete(int id, FormCollection collection)
        {
            try
            {
                // TODO: Add delete logic here

                return RedirectToAction("Index");
            }
            catch
            {
                return View();
            }
        }

        public async Task<JsonResult> ATAPNAsync(string pageUrl, string itemNumber, string dmcTitle)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(pageUrl))
                {
                    return Json(new { error = "The EM page URL is required." }, JsonRequestBehavior.AllowGet);
                }

                if (string.IsNullOrWhiteSpace(itemNumber))
                {
                    return Json(new { error = "The selected part number is required." }, JsonRequestBehavior.AllowGet);
                }

                var emDmc = Path.GetFileNameWithoutExtension(
                    new Uri(pageUrl).AbsolutePath);

                var folderUrl = pageUrl.Substring(
                    0,
                    pageUrl.LastIndexOf('/') + 1);

                //emDmc = "PW1100G-B-72-00-42-02A-720A-B";//TODO : Remove this line after testing
                var lChartRows = ReadLChartRows(emDmc);

                if (lChartRows.Count == 0)
                {
                    return Json(new
                    {
                        mapped_em_eipd_link = false,
                        partNumbers = new List<EAPD>(),
                        base64Image = "",
                        error = "No matching DMC was found in Column H of the L-Chart."
                    }, JsonRequestBehavior.AllowGet);
                }

                var eipdIndexUrl = new Uri(
                    new Uri(folderUrl),
                    EIPD_PAGE).AbsoluteUri;

                var eipdDMCs = await FindDMCStringsAsync(eipdIndexUrl);

                var em_eipd_mapped_PageUrls = await FindEipdPageUrlsByAtaAsync(eipdIndexUrl, eipdDMCs, lChartRows.Select(row => row.ATANumber));

                var eipdLookUpResults = new List<EipdLookupResult>();

                foreach (var eipdPageUrl in em_eipd_mapped_PageUrls)
                {
                    var eipdLookUpResult = new EipdLookupResult();
                    var base64Image = "";
                    var partNumbers = new List<EAPD>();

                    var matches = await FindPartNumbersByNameAsync(
                        eipdPageUrl,
                        itemNumber);

                    if (matches.Count == 0)
                    {
                        continue;
                    }

                    var ataNumber = lChartRows
                        .Select(row => row.ATANumber)
                        .FirstOrDefault(ata => IsAtaMatch(eipdPageUrl, ata));

                    foreach (var partNumber in matches)
                    {
                        partNumber.ATACode = ataNumber ?? "";
                        partNumbers.Add(partNumber);
                    }

                    base64Image = await GetBase64ImageString(eipdPageUrl);

                    eipdLookUpResult.PartNumbers = matches;
                    eipdLookUpResult.EIPDUrl = eipdPageUrl;
                    //eipdLookUpResult.Base64Image = base64Image;

                    eipdLookUpResults.Add(eipdLookUpResult);
                }

                var result = Json(eipdLookUpResults, JsonRequestBehavior.AllowGet);
                result.MaxJsonLength = int.MaxValue; // Set the maximum JSON length to the maximum value
                return result;
            }
            catch (Exception ex)
            {
                return Json(new
                {
                    error = ex.Message
                }, JsonRequestBehavior.AllowGet);
            }
        }

        private async Task<string> GetBase64ImageString(string eipdUrl)
        {
            var client = new HttpClient();
            var html = await client.GetStringAsync(eipdUrl);
            var doc = new HtmlDocument();
            doc.LoadHtml(html);

            var allImages = doc.DocumentNode.SelectNodes("//img");
            var imagesUrls = new List<string>();

            foreach (var img in allImages ?? Enumerable.Empty<HtmlNode>())
            {
                var src = img.GetAttributeValue("src", "");
                imagesUrls.Add(src);
            }

            if (imagesUrls.Count > 1)
            {
                var imageUrl = new Uri(new Uri(eipdUrl), imagesUrls[1]).AbsoluteUri;

                var response = await client.GetAsync(imageUrl);

                response.EnsureSuccessStatusCode();

                var bytes = await response.Content.ReadAsByteArrayAsync();
                var contentType = response.Content.Headers.ContentType?.MediaType;

                //var bytes = await client.GetByteArrayAsync(imageUrl);
                //var contentType = response.Content.Headers.ContentType?.MediaType;
                return $"data:{contentType};base64,{Convert.ToBase64String(bytes)}";


            }

            return "";
        }

        private async Task<List<EAPD>> FindPartNumbersByNameAsync(string pageUrl, string itemName)
        {

            //Remove s||S from itemName if its at the last character in the word

            if (itemName.EndsWith("s", StringComparison.OrdinalIgnoreCase))
            {
                int index = Math.Max(itemName.LastIndexOf('s'), itemName.LastIndexOf('S'));
                itemName = itemName.Remove(index, 1);
            }

            //

            HttpClient client = new HttpClient();
            string html = await client.GetStringAsync(pageUrl);
            var matchedPartNumbers = new List<EAPD>();
            HtmlDocument doc = new HtmlDocument();
            doc.LoadHtml(html);

            // Select table by class (all 4 class names included)
            var table = doc.DocumentNode.SelectSingleNode(
                "//table[contains(@class,'ipcTable') and contains(@class,'rowHoverIncludeApplic') and contains(@class,'setFixedHeaderEnabled')]"
            );

            if (table != null)
            {
                var rows = table.SelectNodes(".//tr");

                if (rows != null)
                {
                    // Find header row
                    var headerRow = rows.FirstOrDefault(r => r.SelectNodes("./th") != null);

                    int descriptionColumn = -1;
                    int quantityColumn = -1;

                    if (headerRow != null)
                    {
                        var headers = headerRow.SelectNodes("./th");

                        for (int i = 0; i < headers.Count; i++)
                        {
                            string headerText = HtmlEntity.DeEntitize(headers[i].InnerText).Trim();

                            if (headerText.Equals("Description", StringComparison.OrdinalIgnoreCase))
                                descriptionColumn = i + 1;          // XPath is 1-based

                            if (headerText.Equals("UPA", StringComparison.OrdinalIgnoreCase))
                                quantityColumn = i + 1;          // XPath is 1-based
                        }
                    }

                    foreach (var row in rows.Where(r => r.SelectNodes("./td") != null))
                    {
                        // 3rd column
                        var firstCell = row.SelectSingleNode("./td[1]/span[last()]");
                        //var secondCell = row.SelectSingleNode("./td[2]/span[last()]");
                        var thirdCell = row.SelectSingleNode($"./td[{descriptionColumn}]/span[last()]");

                        var thirdCellAll = row.SelectSingleNode($"./td[{descriptionColumn}]");

                        if (thirdCell != null)
                        {
                            string thirdCellText = thirdCellAll?.InnerText.Trim();

                            if (!string.IsNullOrWhiteSpace(thirdCellText))
                            {
                                // Matches:
                                // 10A, 10B, 10C, 10 AA, 10CC, etc.
                                //string pattern = $"^{Regex.Escape(itemName.Trim())}\\s*[A-Za-z]+$";

                                if (thirdCellText.IndexOf(itemName, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    // third column - part number
                                    var partNumber3rdCell = row.SelectSingleNode("./td[contains(@class,'comPart')]//a");
                                    var partNumber3rdCellText = partNumber3rdCell?.InnerText.Trim();
                                    partNumber3rdCellText = partNumber3rdCellText.Replace("â€¢", "").Replace("Â", "");

                                    string partDescription4thText = "";

                                    var partDescription4thCell = row.SelectSingleNode("./td[contains(@class,'comDesc')]");

                                    string partDescription4thHtml = "";

                                    if (partDescription4thCell != null)
                                    {
                                        var clone = partDescription4thCell.Clone();

                                        // Remove hyperlinks but keep their text
                                        foreach (var link in clone.SelectNodes(".//a") ?? Enumerable.Empty<HtmlNode>())
                                        {
                                            link.ParentNode.ReplaceChild(
                                                HtmlTextNode.CreateNode(link.InnerText),
                                                link
                                            );
                                        }

                                        // ✅ PUT IT HERE (before InnerHtml extraction)
                                        var indentureNode = clone.SelectSingleNode(".//span[contains(@class,'indenturePartCell')]");
                                        if (indentureNode != null)
                                        {
                                            indentureNode.Remove();
                                        }

                                        partDescription4thHtml = HtmlEntity.DeEntitize(clone.InnerHtml)
                                                                    .Replace("&nbsp;", " ")
                                                                    .Replace("\u00A0", " ")
                                                                    .Replace("Â", " ");
                                    }

                                    var partQuantity5thCell = row.SelectSingleNode($"./td[{quantityColumn}]/span[last()]");

                                    Console.WriteLine("MATCH FOUND: " + thirdCellText);
                                    Console.WriteLine("SECOND COLUMN: " + partNumber3rdCellText);

                                    var eapd = new EAPD();
                                    eapd.ATACode = "";
                                    eapd.PartNumber = partNumber3rdCellText;
                                    eapd.ItemNumber = firstCell?.InnerText.Trim();
                                    eapd.PartDescription = partDescription4thHtml;
                                    eapd.Quantity = partQuantity5thCell.InnerText.Trim();
                                    matchedPartNumbers.Add(eapd);
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                return matchedPartNumbers;
            }
            return matchedPartNumbers;
        }

        public async Task<List<DMCT>> FindDMCStringsAsync(string url)
        {
            HttpClient client = new HttpClient();
            string html = await client.GetStringAsync(url);

            // Load HTML
            HtmlDocument doc = new HtmlDocument();
            doc.LoadHtml(html);

            // Find all nodes having data-dmc attribute
            var nodes = doc.DocumentNode.SelectNodes("//*[@data-dmc]");

            var dmcList = new List<DMCT>();

            if (nodes != null)
            {
                foreach (var node in nodes)
                {
                    string dmc = node.GetAttributeValue("data-dmc", "");
                    string dmcTitle = node.GetAttributeValue("data-commontitle", "");

                    if (!string.IsNullOrWhiteSpace(dmc))
                    {
                        dmcList.Add(new DMCT { DMC = dmc, DMCTitle = dmcTitle });
                    }
                }
            }

            // Print all values
            //foreach (var dmc in dmcList.Distinct())
            //{
            //    Console.WriteLine(dmc);
            //}

            // Implementation to find DMC strings in the given URL
            return dmcList;
        }

        //public async Task<string> GetSubDMCAsync(string DMC)
        //{
        //    //// Example: PW1100G-C-74-00-00-01A-421A-D
        //    //// Needed: C-74-00-00
        //    ///
        //    var parts = DMC.Split('-');

        //    // C + first 3 numeric blocks
        //    return $"{parts[1]}-{parts[2]}-{parts[3]}-{parts[4]}";
        //}

        private List<LChartRow> ReadLChartRows(string eipdDMC)
        {
            //var lChartPath = Server.MapPath("~/LChart_11_Nov_2026.xlsx");

            string lChartPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bin", "LChart_11_Nov_2026.xlsx");

            if (!System.IO.File.Exists(lChartPath))
            {
                throw new FileNotFoundException(
                    "The L-Chart workbook was not found.",
                    lChartPath);
            }

            var rows = new List<LChartRow>();

            using (var package = new ExcelPackage(new FileInfo(lChartPath)))
            {
                //emDmc = "PW1100G-B-72-00-42-02A-720A-B";//TODO : Remove this line after testing
                string code = eipdDMC.Split('-')[6]; // 720A

                var worksheet = (code.StartsWith("7") ||
                                 code.StartsWith("3") ||
                                 code.StartsWith("9"))
                    ? package.Workbook.Worksheets["ASSEMBLY PARTS SHEET"]   // First sheet
                    : package.Workbook.Worksheets["DISASSEMBLY PARTS SHEET"];  // Second sheet

                //var worksheet = package.Workbook.Worksheets.FirstOrDefault();

                if (worksheet == null || worksheet.Dimension == null)
                {
                    return rows;
                }

                for (var row = 7; row <= worksheet.Dimension.End.Row; row++)
                {
                    // Column H: DMC
                    var chartDmc = worksheet.Cells[row, 8].Text.Trim();

                    // Column J: ATA Number
                    var ataNumber = worksheet.Cells[row, 10].Text.Trim();

                    if (string.IsNullOrWhiteSpace(chartDmc) ||
                        string.IsNullOrWhiteSpace(ataNumber))
                    {
                        continue;
                    }

                    // Ignore the header row.
                    if (chartDmc.Equals("DMC", StringComparison.OrdinalIgnoreCase) ||
                        ataNumber.Equals("ATA", StringComparison.OrdinalIgnoreCase) ||
                        ataNumber.IndexOf("ATA", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }

                    if (IsDmcMatch(chartDmc, eipdDMC) &&
                        !rows.Any(row1 => row1.ATANumber.Equals(
                            ataNumber,
                            StringComparison.OrdinalIgnoreCase)))
                    {
                        rows.Add(new LChartRow
                        {
                            DMC = chartDmc,
                            ATANumber = ataNumber
                        });
                    }
                }
            }

            return rows
                .GroupBy(row => row.ATANumber, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();
        }

        private Task<List<string>> FindEipdPageUrlsByAtaAsync(
            string eipdIndexUrl,
            List<DMCT> eipdDMCs,
            IEnumerable<string> ataNumbers)
        {
            var pageUrls = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var eipdDmc in eipdDMCs ?? new List<DMCT>())
            {
                if (eipdDmc.DMC.Contains("PW1100G-C"))
                {
                    continue;
                }

                if (eipdDmc == null ||
                    string.IsNullOrWhiteSpace(eipdDmc.DMC))
                {
                    continue;
                }

                if (!ataNumbers.Any(ata => IsAtaMatch(eipdDmc.DMC, ata)))
                {
                    continue;
                }

                var href = eipdDmc.DMC.EndsWith(
                    ".html",
                    StringComparison.OrdinalIgnoreCase)
                    ? eipdDmc.DMC
                    : eipdDmc.DMC + ".html";

                var pageUrl = new Uri(
                    new Uri(eipdIndexUrl),
                    href).AbsoluteUri;

                pageUrls.Add(pageUrl);
            }

            return Task.FromResult(pageUrls.ToList());
        }

        private static bool IsDmcMatch(string chartDmc, string emDmc)
        {
            var normalizedChartDmc = NormalizeCode(chartDmc);
            var normalizedEmDmc = NormalizeCode(emDmc);

            return normalizedChartDmc.Equals(
                       normalizedEmDmc,
                       StringComparison.OrdinalIgnoreCase) ||
                   normalizedEmDmc.IndexOf(
                       normalizedChartDmc,
                       StringComparison.OrdinalIgnoreCase) >= 0 ||
                   normalizedChartDmc.IndexOf(
                       normalizedEmDmc,
                       StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsAtaMatch(string value, string ataNumber)
        {
            var normalizedValue = NormalizeCode(value);
            var normalizedAta = NormalizeCode(ataNumber);

            return !string.IsNullOrWhiteSpace(normalizedAta) &&
                   normalizedValue.IndexOf(
                       normalizedAta,
                       StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string NormalizeCode(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "";
            }

            return new string(
                value
                    .Where(char.IsLetterOrDigit)
                    .ToArray())
                .ToUpperInvariant();
        }

        private sealed class LChartRow
        {
            public string DMC { get; set; }

            public string ATANumber { get; set; }
        }
    }
}
