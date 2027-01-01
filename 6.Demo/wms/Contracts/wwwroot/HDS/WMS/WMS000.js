'use strict';
let $WMS000 = {
    hook: {
        pageLoad() {
            $demo.start('wms', () => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        },

        grdOutbound_rowDoubleClick(elID, rowIndex, row) {
            const screenID = row.Status == 'PICKED' ? 'WMS031' : 'WMS030';
            location.href = `/view/WMS/${screenID}.html?outboundNo=${encodeURIComponent(row.OutboundNo)}`;
        }
    },

    method: {
        async load() {
            const result = await $demo.call({ functionID: 'LD01', outputs: ['Form', 'Grid', 'Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [summary, zones, outbounds, replenishes] = result;
            syn.$l.get('lblInspect').textContent = $demo.number(summary.InspectCount);
            syn.$l.get('lblPutaway').textContent = $demo.number(summary.PutawayCount);
            syn.$l.get('lblPick').textContent = $demo.number(summary.PickCount);
            syn.$l.get('lblHandover').textContent = $demo.number(summary.HandoverCount);
            syn.$l.get('lblEvent').textContent = $demo.number(summary.EventCount);
            syn.uicontrols.$opengrid.setValue('grdZone', zones);
            syn.uicontrols.$opengrid.setValue('grdOutbound', outbounds);
            syn.uicontrols.$opengrid.setValue('grdReplenish', replenishes);
            $demo.updateGridState('grdOutbound', 'lblOutboundCount', 'divOutboundEmpty');
            $demo.updateGridState('grdReplenish', 'lblReplenishCount', 'divReplenishEmpty');
        }
    }
};
