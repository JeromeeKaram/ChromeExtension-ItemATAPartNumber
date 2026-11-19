using System;
using System.Collections.Generic;
using System.Linq;
using System.Web;

namespace ChromeExtItemATAPartNumber
{
    public class EipdLookupResult
    {
        public string EIPDUrl { get; set; }
        public List<EAPD> PartNumbers { get; set; }
        public string Base64Image { get; set; }
    }
}