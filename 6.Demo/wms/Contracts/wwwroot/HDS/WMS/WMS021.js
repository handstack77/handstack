'use strict';
let $WMS021 = {
    prop: {
        inbound: null
    },

    hook: {
        pageLoad() {
            $demo.start('wms', async () => {
                $this.method.setInbound(null, []);
                await syn.uicontrols.$filedropzone.whenReady('fdzPhoto');
                const inboundNo = syn.$r.query('inboundNo');
                if ($string.isNullOrEmpty(inboundNo) == false && await $this.method.load(inboundNo) == true) {
                    await syn.uicontrols.$filedropzone.load('fdzPhoto', $this.prop.inbound.PhotoKey);
                    syn.uicontrols.$filedropzone.setDisabled('fdzPhoto', false);
                }
            });
        }
    },

    event: {
        btnList_click() {
            location.href = '/view/WMS/WMS020.html';
        },

        async btnInspect_click() {
            const inbound = $this.prop.inbound;
            const receivedQty = Number(syn.$l.get('txtReceivedQty').value);
            const remark = syn.$l.get('txtInspectRemark').value.trim();
            if (Number.isInteger(receivedQty) == false || receivedQty < 1 || receivedQty > inbound.ExpectedQty) {
                syn.$w.alert(`검수 수량은 1에서 ${inbound.ExpectedQty} 사이로 입력하세요`);
                return;
            }

            if (receivedQty != inbound.ExpectedQty && remark == '') {
                syn.$w.alert('검수 수량이 예정 수량과 다르면 사유를 입력하세요');
                return;
            }

            const result = await $demo.call({ functionID: 'UD01', values: { InboundNo: inbound.InboundNo, ReceivedQty: receivedQty, InspectRemark: remark }, outputs: ['Form'] });
            if (result) {
                syn.$w.notify('success', `${result[0].LotNo} 로트로 검수했습니다`);
                $this.method.load(inbound.InboundNo);
            }
        },

        btnFindLocation_click() {
            const inbound = $this.prop.inbound;
            $demo.openPopup({
                title: '로케이션 찾기',
                src: `/view/WMS/WMS011.html?warehouseCode=${inbound.WarehouseCode}&itemCode=${encodeURIComponent(inbound.ItemCode)}&qty=${syn.$l.get('txtPutQty').value || 1}`,
                onResponse(location) {
                    syn.$l.get('txtToLocation').value = location.LocationCode;
                    syn.$l.get('txtPutQty').value = Math.min(location.FreeQty, Number(syn.$l.get('txtPutQty').value) || inbound.RemainQty);
                }
            });
        },

        async btnPutaway_click() {
            const inbound = $this.prop.inbound;
            const putQty = Number(syn.$l.get('txtPutQty').value);
            const toLocation = syn.$l.get('txtToLocation').value.trim().toUpperCase();
            if (toLocation == '' || Number.isInteger(putQty) == false || putQty < 1 || putQty > inbound.RemainQty) {
                syn.$w.alert(`로케이션과 1에서 ${inbound.RemainQty} 사이의 수량을 입력하세요`);
                return;
            }

            const result = await $demo.call({ functionID: 'UD02', values: { InboundNo: inbound.InboundNo, ToLocation: toLocation, PutQty: putQty }, outputs: ['Form'] });
            if (result) {
                syn.$w.notify('success', `${toLocation}에 ${putQty}개를 적치했습니다`);
                $this.method.load(inbound.InboundNo);
            }
        },

        async btnLabel_click() {
            await $wms.makeLabel({ InboundNo: $this.prop.inbound.InboundNo });
        },

        btnPrint_click() {
            $wms.printLabel();
        },

        fdzPhoto_uploadSuccess(evt) {
            syn.$w.notify('success', `${evt.detail.item.FileName} 파일을 저장했습니다`);
        },

        fdzPhoto_uploadError(evt) {
            syn.$w.alert(evt.detail.message);
        },

        fdzPhoto_fileRejected(evt) {
            syn.$w.alert(evt.detail.reason);
        }
    },

    method: {
        async load(inboundNo) {
            const result = await $demo.call({ functionID: 'GD01', values: { InboundNo: inboundNo }, outputs: ['Form', 'Grid'] });
            if (result) {
                $this.method.setInbound(result[0], result[1]);
            }

            return result != null;
        },

        setInbound(inbound, putaways) {
            const names = { EXPECTED: '검수 대기', RECEIVED: '적치 중', STORED: '적치 완료' };
            const status = inbound ? inbound.Status : '';
            $this.prop.inbound = inbound;
            syn.$l.get('lblStatus').textContent = names[status] || '-';
            if (inbound) {
                syn.$l.get('txtInboundNo').value = inbound.InboundNo;
                syn.$l.get('txtPartnerName').value = inbound.PartnerName;
                syn.$l.get('txtItemName').value = `${inbound.ItemCode} ${inbound.ItemName}`;
                syn.$l.get('txtLotNo').value = inbound.LotNo;
                syn.$l.get('txtExpectedQty').value = $demo.number(inbound.ExpectedQty);
                syn.$l.get('txtReceivedQty').value = status == 'EXPECTED' ? inbound.ExpectedQty : inbound.ReceivedQty;
                syn.$l.get('txtInspectRemark').value = inbound.InspectRemark;
                syn.$l.get('txtToLocation').value = '';
                syn.$l.get('txtPutQty').value = inbound.RemainQty || '';
                syn.$l.get('lblRemain').textContent = `남은 수량 ${$demo.number(inbound.RemainQty)}`;
            }
            else {
                syn.uicontrols.$filedropzone.setDisabled('fdzPhoto', true);
            }

            ['txtReceivedQty', 'txtInspectRemark', 'btnInspect'].forEach((id) => {
                syn.$l.get(id).disabled = status != 'EXPECTED';
            });
            ['txtToLocation', 'txtPutQty', 'btnFindLocation', 'btnPutaway'].forEach((id) => {
                syn.$l.get(id).disabled = status != 'RECEIVED';
            });
            syn.$l.get('btnLabel').disabled = ['RECEIVED', 'STORED'].includes(status) == false;
            syn.$l.get('btnPrint').disabled = syn.$l.get('divLabel').classList.contains('hidden');
            syn.uicontrols.$opengrid.setValue('grdPutaway', putaways);
        }
    }
};
