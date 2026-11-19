console.log("eventPage.js loaded");
chrome.runtime.onInstalled.addListener(() => {
    chrome.contextMenus.removeAll(() => {

        // Parent menu (this becomes the “extension name group”)
        chrome.contextMenus.create({
            id: "rootMenu",
            title: "Chrome Extension - EIPD",
            contexts: ["all"]
        });

        // Child menu (your actual action)
        chrome.contextMenus.create({
            id: "selectedItemNumber",
            parentId: "rootMenu",
            title: "Find ATA Code && Part Number",
            contexts: ["selection"]
        });

    });
});

chrome.contextMenus.onClicked.addListener(async function (clickData, tab) {

    try {

        if (clickData.menuItemId === "selectedItemNumber" &&
            clickData.selectionText) {

            const itemNumber = clickData.selectionText.trim();

            // current page URL
            const pageUrl = tab.url;

            const fileName = pageUrl.split('/').pop();

            const arraySplitByDash = fileName.split('-');

            const ataCode = arraySplitByDash[2] + arraySplitByDash[3] + arraySplitByDash[4];

            const response = await chrome.tabs.sendMessage(
                tab.id,
                {
                    action: "getDmcTitle"
                }
            );

            const dmcTitle = response?.dmcTitle || "";

            console.log("DMC Title:", dmcTitle);

            // API URL
            const url = new URL(
                "http://localhost/ChromeExtItemATAPartNumber/ItemATAPartNumber/ATAPNAsync"
            );

            url.searchParams.append("itemNumber", itemNumber);
            url.searchParams.append("pageUrl", pageUrl);
            url.searchParams.append("dmcTitle", dmcTitle);

            fetch(url)
                .then(response => response.json())
                .then(result => {
                    console.log("RESULT:", result);
                    test(result, itemNumber, ataCode);
                }).catch(err => {

                    alert("API Error: " + err.message);
                });
        }
    }
    catch (e) {

        alert("Error " + e);
        console.log(e);
    }
});


chrome.storage.onChanged.addListener(function (changes, storageName) {
    if (
        changes &&
        changes.total &&
        changes.total.newValue != null
    ) {

        chrome.action.setBadgeText({
            text: String(changes.total.newValue)
        });

    }
});



async function alert({
    html,
    title = chrome.runtime.getManifest().name,
    width = 600,
    height = 400,
    left,
    top,
}) {
    const w = left == null && top == null && await chrome.windows.getCurrent();
    const w2 = await chrome.windows.create({
        url: `data:text/html,<title>${title}</title>${html}`.replace(/#/g, '%23'),
        type: 'popup',
        left: left ?? Math.floor(w.left + (w.width - width) / 2),
        top: top ?? Math.floor(w.top + (w.height - height) / 2),
        height,
        width,
    });
    return new Promise(resolve => {
        chrome.windows.onRemoved.addListener(onRemoved, { windowTypes: ['popup'] });
        function onRemoved(id) {
            if (id === w2.id) {
                chrome.windows.onRemoved.removeListener(onRemoved);
                resolve();
            }
        }
    });
}

async function test(eipdLookUpResult, itemNumber, ataCode) {

    console.log(eipdLookUpResult);

    //const returnedItems = result;

    if (!eipdLookUpResult.length) {
        await alert({
            html: "<div>No results found.</div>"
        });
        return;
    }

    let allContent = "";

    for (const item of eipdLookUpResult) {

        let tableRows = "";

        const parts = item.PartNumbers || item.partNumbers || [];

        if (parts.length > 0) {

            parts.forEach(part => {

                tableRows += `
                    <tr>
                        <td style="text-align:center;font-weight:bold;">
                            ${part.ItemNumber || ""}
                        </td>
                        <td style="text-align:center;">
                            ${part.PartNumber || ""}
                        </td>
                        <td>
                            ${part.PartDescription || ""}
                        </td>
                        <td style="text-align:center;">
                            ${part.Quantity || ""}
                        </td>
                    </tr>
                `;
            });

        } else {

            tableRows = `
                <tr>
                    <td colspan="4" style="text-align:center;color:red;">
                        Part Numbers Not Found
                    </td>
                </tr>
            `;
        }

        const resultAtaCode =
            parts?.[0]?.ATACode ||
            item.ATACode ||
            ataCode ||
            "";

        const imageHtml = item.Base64Image
            ? `
                <div style="text-align:center;margin-bottom:15px;">
                    <img
                        src="${item.Base64Image}"
                        style="
                            max-width:100%;
                            max-height:300px;
                            border:1px solid #ccc;
                            border-radius:6px;
                        "
                    />
                </div>
            `
            : "";

        allContent += `
            <div style="
                margin-bottom:30px;
                padding-bottom:20px;
                border-bottom:2px solid #ddd;
            ">

                <div style="margin-bottom:10px;">
                    <b>Selected Item:</b> ${itemNumber}
                </div>

                <div style="margin-bottom:10px;">
                    <b>ATA Code:</b> ${resultAtaCode}
                </div>

                ${imageHtml}

                <table style="
                    width:100%;
                    border-collapse:collapse;
                    margin-top:10px;
                ">
                    <thead>
                        <tr style="
                            background:#2f5bea;
                            color:white;
                        ">
                            <th style="padding:8px;border:1px solid #ddd;">Item Number</th>
                            <th style="padding:8px;border:1px solid #ddd;">Part Number</th>
                            <th style="padding:8px;border:1px solid #ddd;">Part Description</th>
                            <th style="padding:8px;border:1px solid #ddd;">Quantity</th>
                        </tr>
                    </thead>
                    <tbody>
                        ${tableRows}
                    </tbody>
                </table>

            </div>
        `;
    }

    console.log("Tables created:", eipdLookUpResult.length);

    await alert({
        html: `
            <div style="
                max-height:700px;
                overflow-y:auto;
                padding:10px;
            ">
                ${allContent}
            </div>
        `
    });
}

