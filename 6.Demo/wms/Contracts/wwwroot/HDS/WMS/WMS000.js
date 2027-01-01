'use strict';
let $WMS000 = {
    hook: {
        pageLoad() {
            $wms.start('wms', () => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        },

        grdOutbound_cellDoubleClick({ item: row }) {
            const screenID = row.Status == 'PICKED' ? 'WMS031' : 'WMS030';
            location.href = `/view/WMS/${screenID}.html?outboundNo=${encodeURIComponent(row.OutboundNo)}`;
        }
    },

    method: {
        async load() {
            const result = await $wms.call({ functionID: 'LD01', outputs: ['Form', 'Grid', 'Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [summary, zones, outbounds, replenishes] = result;
            syn.$l.get('lblInspect').textContent = $wms.number(summary.InspectCount);
            syn.$l.get('lblPutaway').textContent = $wms.number(summary.PutawayCount);
            syn.$l.get('lblPick').textContent = $wms.number(summary.PickCount);
            syn.$l.get('lblHandover').textContent = $wms.number(summary.HandoverCount);
            syn.$l.get('lblEvent').textContent = $wms.number(summary.EventCount);
            syn.uicontrols.$auigrid.setValue('grdZone', zones);
            syn.uicontrols.$auigrid.setValue('grdOutbound', outbounds);
            syn.uicontrols.$auigrid.setValue('grdReplenish', replenishes);
            $wms.updateGridState('grdOutbound', 'lblOutboundCount', 'divOutboundEmpty');
            $wms.updateGridState('grdReplenish', 'lblReplenishCount', 'divReplenishEmpty');
        }
    }
};
