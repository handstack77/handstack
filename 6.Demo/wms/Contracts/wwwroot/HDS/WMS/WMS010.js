'use strict';
let $WMS010 = {
    prop: {
        stock: null
    },

    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Stock' }],
            callback() {
                $wms.updateGridState('grdStock', 'lblStockCount', 'divStockEmpty');
                $this.method.selectStock(null);
            }
        },

        LD02: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'History' }]
        },

        MD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }, { type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', `${syn.$l.get('txtMoveNo').value} 번호로 재고를 옮겼습니다`);
                syn.$l.get('txtMoveNo').value = '';
                syn.$w.transactionAction('LD01');
            }
        },

        MD02: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', '실사 수량으로 재고를 조정했습니다');
                syn.$w.transactionAction('LD01');
            }
        }
    },

    hook: {
        pageLoad() {
            $wms.start('wms', () => syn.$w.transactionAction('LD01'));
        }
    },

    event: {
        btnSearch_click() {
            syn.$w.transactionAction('LD01');
        },

        btnExport_click() {
            syn.uicontrols.$auigrid.exportFile('grdStock', { fileName: 'wms-stock.xlsx', exceptHiddenColumn: true });
        },

        grdStock_cellClick({ item: row }) {
            $this.method.selectStock(row.LotNo == '' ? null : row);
        },

        btnFindLocation_click() {
            const stock = $this.prop.stock;
            $wms.openPopup({
                title: '로케이션 찾기',
                src: `/view/WMS/WMS011.html?warehouseCode=${stock.WarehouseCode}&itemCode=${encodeURIComponent(stock.ItemCode)}&qty=${syn.$l.get('txtMoveQty').value || 1}`,
                onResponse(location) {
                    syn.$l.get('txtToLocation').value = location.LocationCode;
                }
            });
        },

        btnMove_click() {
            const moveQty = Number(syn.$l.get('txtMoveQty').value);
            const toLocation = syn.$l.get('txtToLocation').value.trim().toUpperCase();
            if (toLocation == '' || Number.isInteger(moveQty) == false || moveQty <= 0) {
                syn.$w.alert('받는 로케이션과 1 이상의 이동 수량을 입력하세요');
                return;
            }

            syn.$l.get('txtToLocation').value = toLocation;
            syn.$w.transactionAction('MD01');
        },

        btnAdjust_click() {
            const locationCode = syn.$l.get('txtLocationCode').value.trim().toUpperCase();
            const lotNo = syn.$l.get('txtLotNo').value.trim().toUpperCase();
            if (locationCode == '' || lotNo == '') {
                syn.$w.alert('실사할 로케이션과 로트 번호를 입력하세요');
                return;
            }

            const countedQty = syn.$l.get('txtCountedQty').value;
            if (countedQty == '' || Number.isInteger(Number(countedQty)) == false || Number(countedQty) < 0) {
                syn.$w.alert('실사 수량은 0 이상의 정수로 입력하세요');
                return;
            }

            syn.$l.get('txtLocationCode').value = locationCode;
            syn.$l.get('txtLotNo').value = lotNo;
            $wms.confirm(`${locationCode}에 있는 ${lotNo}의 현재고를 ${countedQty}(으)로 맞출까요?`, '실사 조정', () => syn.$w.transactionAction('MD02'));
        }
    },

    method: {
        selectStock(stock) {
            $this.prop.stock = stock;
            syn.$l.get('txtLocationCode').value = stock ? stock.LocationCode : '';
            syn.$l.get('txtLotNo').value = stock ? stock.LotNo : '';
            syn.$l.get('txtItemCode').value = stock ? stock.ItemCode : '';
            syn.$l.get('txtToLocation').value = '';
            syn.$l.get('txtMoveQty').value = stock ? stock.Available : '';
            syn.$l.get('txtCountedQty').value = stock ? stock.OnHand : '';
            syn.$l.get('txtRemark').value = '';
            syn.$l.get('lblLotNo').textContent = stock ? `${stock.LotNo} ${stock.ItemName}` : '재고를 선택하세요';
            ['btnFindLocation', 'btnMove'].forEach((id) => {
                syn.$l.get(id).disabled = stock == null;
            });
            if (stock) {
                syn.$w.transactionAction('LD02');
            }
            else {
                syn.uicontrols.$auigrid.clear('grdHistory');
            }
        }
    }
};
