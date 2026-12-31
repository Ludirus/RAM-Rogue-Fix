using System.Threading.Tasks;

namespace RBX_Alt_Manager.Classes
{
    internal static class RogueLineage
    {
        internal const string Url = "https://www.roblox.com/games/3016661674/Rogue-Lineage";

        private const string Click = @"(function (confirm) {
            if (location.origin !== 'https://www.roblox.com' || !/^\/games\/3016661674(?:\/|$)/.test(location.pathname)) return false;
            const enabled = button => {
                if (!button || button.closest(':disabled, [aria-disabled=true], [data-disabled], [inert], [hidden], [aria-hidden=true]')) return false;
                const style = getComputedStyle(button);
                if (!button.getClientRects().length || style.visibility !== 'visible' || style.pointerEvents === 'none' || Number(style.opacity) < 1) return false;
                const bounds = button.getBoundingClientRect();
                return button.contains(document.elementFromPoint(bounds.left + bounds.width / 2, bounds.top + bounds.height / 2));
            };
            let layer;
            if (!confirm) {
                if (document.querySelector('[role=dialog][data-state=open]')) return false;
                layer = document.querySelector('#game-details-play-button-container > button > div');
            } else {
                const dialogs = document.querySelectorAll('#radix-7:not([data-state=closed]), [role=dialog][data-state=open], [id^=radix-][role=dialog]:not([data-state=closed])');
                if (dialogs.length !== 1) return false;
                const dialog = dialogs[0];
                if (!/\brogue lineage\b/i.test(dialog.innerText)) return false;
                const actions = dialog.querySelectorAll('div.padding-x-xlarge.padding-bottom-xlarge.flex.flex-col[class~=""mt-[40px]""] > div > div > button > div');
                if (actions.length !== 1) return false;
                layer = actions[0];
                const button = layer.parentElement;
                const label = (button.getAttribute('aria-label') || button.innerText).trim();
                if (!/^(buy|purchase)\b/i.test(label) || /\b(cancel|insufficient|not enough)\b/i.test(label)) return false;
            }
            if (!layer || layer.dataset.testid !== 'foundation-web-state-layer' || !enabled(layer.parentElement)) return false;
            layer.click();
            return true;
        })";

        internal static async Task PurchaseAsync(CdpClient cdp)
        {
            for (int attempt = 0; attempt < 40; attempt++)
            {
                if ((bool?)await cdp.EvalAsync(Click + "(false)").ConfigureAwait(false) == true)
                {
                    await Task.Delay(2000).ConfigureAwait(false);
                    await cdp.EvalAsync(Click + "(true)").ConfigureAwait(false);
                    return;
                }
                await Task.Delay(300).ConfigureAwait(false);
            }
        }
    }
}
