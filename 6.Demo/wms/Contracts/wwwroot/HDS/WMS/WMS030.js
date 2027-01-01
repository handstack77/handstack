'use strict';
let $WMS030 = {
    prop: {
        outbound: null,
        nextPick: null
    },

    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Outbound' }],
            callback() {
                $demo.updateGridState('grdOutbound', 'lblOutboundCount', 'divOutboundEmpty');
                const outboundNo = syn.$l.get('txtOutboundNo').value;
                $this.method.selectOutbound(syn.uicontrols.$opengrid.getGridData('grdOutbound').find((row) => row.OutboundNo == outboundNo) || null);
            }
        },

        LD02: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Line' }, { type: 'Grid', dataFieldID: 'Pick' }],
            callback() {
                $this.method.guideNextPick();
            }
        },

        MD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }, { type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                const count = Number(syn.$l.get('txtEventCount').value);
                const lateCount = Number(syn.$l.get('txtLateCount').value);
                syn.$w.notify(count > 0 ? 'success' : 'information', count > 0 ? `업무 이벤트 ${count}건을 반영했습니다` : '새 업무 이벤트가 없습니다');
                if (lateCount > 0) {
                    syn.$w.alert(`이미 출고해서 취소하지 못한 품목이 ${lateCount}건 있습니다. 작업 기록에서 확인하세요`);
                }

                syn.$l.get('txtBaseLogID').value = '';
                syn.$w.transactionAction('LD01');
            }
        },

        UW01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', '오래된 로트부터 재고를 예약했습니다');
                syn.$w.transactionAction('LD01');
            }
        },

        UD02: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', `${$this.prop.nextPick.LocationCode} 피킹을 확인했습니다`);
                syn.$w.transactionAction('LD01');
            }
        },

        UD03: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '출고를 취소하고 예약한 재고를 풀었습니다');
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
        btnSearch_click() {
            syn.$w.transactionAction('LD01');
        },

        btnSync_click() {
            syn.$w.transactionAction('MD01');
        },

        grdOutbound_rowClick(elID, rowIndex, row) {
            $this.method.selectOutbound(row);
        },

        btnAllocate_click() {
            syn.$w.transactionAction('UW01', { commandType: 'W', endpoint: 'workflow' });
        },

        btnCancel_click() {
            const outbound = $this.prop.outbound;
            $demo.confirm(`${outbound.OutboundNo} 출고를 취소할까요? 이미 피킹한 재고는 입고장으로 돌아갑니다.`, '출고 취소', () => syn.$w.transactionAction('UD03'));
        },

        grdPick_rowDoubleClick(elID, rowIndex, row) {
            syn.$l.get('txtScanLotNo').value = row.LotNo;
        },

        txtScanLotNo_keydown(evt) {
            if (evt.key == 'Enter') {
                evt.preventDefault();
                $this.method.confirmPick();
            }
        },

        btnPick_click() {
            $this.method.confirmPick();
        },

        btnHandover_click() {
            location.href = `/view/WMS/WMS031.html?outboundNo=${encodeURIComponent($this.prop.outbound.OutboundNo)}`;
        }
    },

    method: {
        selectOutbound(outbound) {
            const status = outbound ? outbound.Status : '';
            $this.prop.outbound = outbound;
            syn.$l.get('txtOutboundNo').value = outbound ? outbound.OutboundNo : '';
            syn.$l.get('lblOutboundNo').textContent = outbound ? `${outbound.OutboundNo} ${outbound.PartnerName}` : '출고를 선택하세요';
            syn.$l.get('btnAllocate').disabled = status != 'READY';
            syn.$l.get('btnCancel').disabled = ['READY', 'ALLOCATED', 'PICKED'].includes(status) == false;
            syn.$l.get('btnHandover').disabled = ['PICKED', 'SHIPPED'].includes(status) == false;
            if (outbound) {
                syn.$w.transactionAction('LD02');
            }
            else {
                syn.uicontrols.$opengrid.clear('grdLine');
                syn.uicontrols.$opengrid.clear('grdPick');
                $this.method.guideNextPick();
            }
        },

        guideNextPick() {
            const status = $this.prop.outbound ? $this.prop.outbound.Status : '';
            const pick = status == 'ALLOCATED' ? syn.uicontrols.$opengrid.getGridData('grdPick').find((row) => row.Status == 'WAIT') : null;
            const scanBox = syn.$l.get('txtScanLotNo');
            $this.prop.nextPick = pick || null;
            syn.$l.get('txtPickSeq').value = pick ? pick.PickSeq : '';
            syn.$l.get('divNextPick').textContent = pick
                ? `다음 위치 ${pick.LocationCode}에서 ${pick.ItemName} ${$demo.number(pick.Qty)}개를 꺼내고 로트 ${pick.LotNo}를 스캔하세요.`
                : (['PICKED', 'SHIPPED'].includes(status) ? '피킹을 모두 마쳤습니다.' : '재고를 할당하면 피킹할 위치를 안내합니다.');
            scanBox.value = '';
            scanBox.disabled = pick == null;
            syn.$l.get('btnPick').disabled = pick == null;
            if (pick) {
                scanBox.focus();
            }
        },

        confirmPick() {
            const scanBox = syn.$l.get('txtScanLotNo');
            scanBox.value = scanBox.value.trim().toUpperCase();
            if (scanBox.value == '') {
                syn.$w.alert('로트 번호를 스캔하거나 입력하세요');
                return;
            }

            syn.$w.transactionAction('UD02');
        }
    }
};
