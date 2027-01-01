'use strict';
let $WMS031 = {
    prop: {
        outbound: null
    },

    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Outbound' }],
            callback() {
                $demo.updateGridState('grdOutbound', 'lblOutboundCount', 'divOutboundEmpty');
                $this.method.loadOutbound(syn.$l.get('txtOutboundNo').value);
            }
        },

        UD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', '서명을 저장하고 출고를 마쳤습니다');
                syn.$w.transactionAction('LD01');
            }
        },

        MW01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', '운송을 예약하고 송장 번호를 저장했습니다');
                syn.$w.transactionAction('LD01');
            }
        }
    },

    hook: {
        pageLoad() {
            $demo.start('wms', () => {
                syn.$l.get('txtOutboundNo').value = syn.$r.query('outboundNo') || '';
                syn.$w.transactionAction('LD01');
            });
        }
    },

    event: {
        btnRefresh_click() {
            syn.$w.transactionAction('LD01');
        },

        grdOutbound_rowClick(elID, rowIndex, row) {
            $wms.clearLabel();
            $this.method.loadOutbound(row.OutboundNo);
        },

        btnClearSign_click() {
            syn.uicontrols.$signaturepad.clear('sigReceiver');
        },

        btnShip_click() {
            if (syn.$l.get('txtReceiverName').value.trim() == '') {
                syn.$w.alert('인수자 이름을 입력하세요');
                return;
            }

            if (syn.uicontrols.$signaturepad.isEmpty('sigReceiver') == true) {
                syn.$w.alert('인수자 서명을 받으세요');
                return;
            }

            syn.$l.get('txtSignatureImage').value = syn.uicontrols.$signaturepad.getValue('sigReceiver');
            syn.$w.transactionAction('UD01');
        },

        btnBook_click() {
            syn.$w.transactionAction('MW01', { commandType: 'W', endpoint: 'workflow' });
        },

        async btnLabel_click() {
            await $wms.makeLabel({ OutboundNo: $this.prop.outbound.OutboundNo });
        },

        btnPrint_click() {
            $wms.printLabel();
        }
    },

    method: {
        async loadOutbound(outboundNo) {
            const result = outboundNo == '' ? [null, []] : await $demo.call({ functionID: 'GD01', values: { OutboundNo: outboundNo }, outputs: ['Form', 'Grid'] });
            if (result == null) {
                return;
            }

            const [outbound, loads] = result;
            const isWaiting = outbound != null && outbound.Status == 'PICKED';
            const isShipped = outbound != null && outbound.Status == 'SHIPPED';
            $this.prop.outbound = outbound;
            syn.$l.get('txtOutboundNo').value = outbound ? outbound.OutboundNo : '';
            syn.$l.get('lblOutboundNo').textContent = outbound ? `${outbound.OutboundNo} ${outbound.PartnerName}` : '출고를 선택하세요';
            syn.$l.get('txtReceiverName').value = outbound ? outbound.ReceiverName : '';
            syn.$l.get('txtVehicleNo').value = outbound ? outbound.VehicleNo : '';
            syn.$l.get('lblTrackingNo').textContent = outbound && outbound.TrackingNo ? `${outbound.CarrierName} ${outbound.TrackingNo}` : '';
            syn.uicontrols.$opengrid.setValue('grdLoad', loads);
            await syn.uicontrols.$signaturepad.setValue('sigReceiver', outbound ? outbound.SignatureImage : '');
            syn.uicontrols.$signaturepad.setReadOnly('sigReceiver', isWaiting == false);
            ['txtReceiverName', 'txtVehicleNo', 'btnClearSign', 'btnShip'].forEach((id) => {
                syn.$l.get(id).disabled = isWaiting == false;
            });
            syn.$l.get('btnBook').disabled = isShipped == false || outbound.TrackingNo != '';
            syn.$l.get('btnLabel').disabled = outbound == null;
            syn.$l.get('btnPrint').disabled = syn.$l.get('divLabel').classList.contains('hidden');
        }
    }
};
