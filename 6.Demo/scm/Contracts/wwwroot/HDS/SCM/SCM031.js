'use strict';
let $SCM031 = {
    prop: {
        failProbe: null
    },

    hook: {
        pageLoad() {
            $demo.start('scm', async () => {
                const showError = syn.$w.serviceClientException;
                syn.$w.serviceClientException = (...args) => {
                    if ($this.prop.failProbe) {
                        $this.prop.failProbe();
                    }
                    else {
                        showError(...args);
                    }
                };
                await $this.method.loadSites();
                $this.method.connect();
            });
        }
    },

    event: {
        async btnSync_click() {
            const result = await $demo.call({ functionID: 'UW01', commandType: 'W', outputs: ['Form'] });
            if (result) {
                syn.$w.notify('success', `노드 ${result[0].NodeCount}개와 관계 ${result[0].LinkCount}개를 옮겼습니다`);
                $this.method.connect();
            }
        },

        btnRetry_click() {
            $this.method.connect();
        },

        ddlSite_change() {
            $this.method.analyze();
        }
    },

    method: {
        async loadSites() {
            const result = await $demo.call({ functionID: 'LD02', outputs: ['Grid'], noProgress: true });
            if (result) {
                syn.$l.get('ddlSite').replaceChildren(...result[0].map((site) => new Option(`${site.SiteName} (${site.Tier}차, ${site.Region})`, site.SiteCode)));
            }
        },

        show(panelID) {
            ['divConnecting', 'divGraphNotice', 'divSyncNotice', 'divAnalysis'].forEach((id) => {
                syn.$l.get(id).classList.toggle('hidden', id != panelID);
            });
        },

        graph(functionID, values) {
            return $demo.call({ functionID: functionID, commandType: 'G', values: values, outputs: [functionID == 'GG01' ? 'Form' : 'Grid'], noProgress: true });
        },

        probe() {
            return new Promise((resolve) => {
                const finish = (state) => {
                    $this.prop.failProbe = null;
                    resolve(state);
                };
                $this.prop.failProbe = () => finish(null);
                setTimeout(() => resolve(null), 8000);
                $this.method.graph('GG01').then(finish);
            });
        },

        async connect() {
            $this.method.show('divConnecting');
            syn.$l.get('btnSync').disabled = true;
            const state = await $this.method.probe();
            syn.$l.get('btnSync').disabled = state == null;
            if (state == null) {
                $this.method.show('divGraphNotice');
                return;
            }

            if ($string.isNullOrEmpty(state[0].SyncedAt)) {
                $this.method.show('divSyncNotice');
                return;
            }

            $this.method.show('divAnalysis');
            syn.$l.get('lblSyncedAt').textContent = state[0].SyncedAt.replace('T', ' ').slice(0, 19);
            const [common, longest] = await Promise.all([$this.method.graph('LG02'), $this.method.graph('LG03')]);
            syn.uicontrols.$opengrid.setValue('grdCommon', common ? common[0] : []);
            syn.uicontrols.$opengrid.setValue('grdLongest', longest ? longest[0] : []);
            $this.method.analyze();
        },

        async analyze() {
            const siteCode = syn.$l.get('ddlSite').value;
            const values = { SiteCode: siteCode };
            const [impacts, customers, nodes, links] = await Promise.all(['LG01', 'LG05', 'LG04', 'LG06'].map((functionID) => $this.method.graph(functionID, values)));
            if ([impacts, customers, nodes, links].includes(null) || syn.$l.get('ddlSite').value != siteCode) {
                return;
            }

            syn.uicontrols.$opengrid.setValue('grdImpact', impacts[0]);
            syn.uicontrols.$opengrid.setValue('grdCustomer', customers[0]);
            $demo.updateGridState('grdImpact', 'lblImpactCount', 'divImpactEmpty');
            $demo.updateGridState('grdCustomer', 'lblCustomerCount', 'divCustomerEmpty');
            $this.method.drawGraph(siteCode, nodes[0], links[0]);
        },

        drawGraph(siteCode, nodes, links) {
            const columns = ['TIER2', 'TIER1', 'RM', 'SF', 'FG', 'CUSTOMER'];
            const names = ['2차 거점', '1차 공급사', '원재료', '반제품', '제품', '고객'];
            const affected = new Set(nodes.filter((node) => node.AffectedYN == 'Y').map((node) => node.Code));
            const data = columns.flatMap((type, columnIndex) => {
                const group = nodes.filter((node) => node.NodeType == type);
                return group.map((node, index) => ({
                    id: node.Code,
                    name: node.Name,
                    x: columnIndex * 150,
                    y: (index + 1) * 480 / (group.length + 1),
                    symbol: type.startsWith('TIER') ? 'rect' : type == 'CUSTOMER' ? 'diamond' : 'circle',
                    symbolSize: node.Code == siteCode ? 26 : 18,
                    itemStyle: { color: node.Code == siteCode ? '#b42318' : affected.has(node.Code) ? '#e8833a' : '#8a94a6' },
                    label: { fontWeight: node.Code == siteCode ? 'bold' : 'normal' }
                }));
            });
            syn.uicontrols.$echarts.getControl('chtGraph').chart.setOption({
                tooltip: {},
                graphic: names.map((name, index) => ({ type: 'text', left: `${3 + index * 17.5}%`, top: 0, style: { text: name, fill: '#667085', fontSize: 12 } })),
                series: [{
                    type: 'graph',
                    layout: 'none',
                    top: 48,
                    bottom: 32,
                    left: 40,
                    right: 40,
                    data: data,
                    edges: links.map((link) => {
                        const isAffected = affected.has(link.SourceCode) && affected.has(link.TargetCode);
                        return { source: link.SourceCode, target: link.TargetCode, lineStyle: { color: isAffected ? '#e8833a' : '#c5cbd5', width: isAffected ? 2 : 1, curveness: 0.08 } };
                    }),
                    edgeSymbol: ['none', 'arrow'],
                    edgeSymbolSize: 7,
                    label: { show: true, position: 'bottom', fontSize: 11 }
                }]
            }, { notMerge: true });
        }
    }
};
