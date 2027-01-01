'use strict';
let $ERP031 = {
    prop: {
        status: 'DRAFT'
    },

    transaction: {
        MD01: {
            inputs: [
                { type: 'Row', dataFieldID: 'MainForm' },
                { type: 'List', dataFieldID: 'OrderLine' },
                { type: 'Row', dataFieldID: 'MainForm' }
            ],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', '수주를 저장했습니다');
                $this.method.loadOrder(syn.$l.get('txtOrderNo').value);
            }
        }
    },

    hook: {
        pageLoad() {
            $demo.start('erp', async () => {
                await $this.method.loadPartners();
                const orderNo = syn.$r.query('orderNo');
                if ($string.isNullOrEmpty(orderNo) == false) {
                    await $this.method.loadOrder(orderNo);
                }
                else {
                    $this.method.setEditable('DRAFT');
                }
            });
        }
    },

    event: {
        btnList_click() {
            location.href = '/view/ERP/ERP030.html';
        },

        btnNew_click() {
            location.href = '/view/ERP/ERP031.html';
        },

        btnAddItem_click() {
            $demo.openPopup({
                title: '품목 찾기',
                src: '/view/DMO/DMO010.html?itemType=FG',
                onResponse(item) {
                    const lines = $this.method.getLines();
                    syn.uicontrols.$opengrid.insertRow('grdOrderLine', {
                        OrderNo: syn.$l.get('txtOrderNo').value,
                        LineNo: Math.max(0, ...syn.uicontrols.$opengrid.getGridData('grdOrderLine').map((line) => Number(line.LineNo))) + 1,
                        ItemCode: item.ItemCode,
                        ItemName: item.ItemName,
                        Qty: 1,
                        UnitPrice: item.SalesPrice,
                        DiscountRate: 0,
                        SupplyAmount: item.SalesPrice,
                        VatAmount: Math.floor(item.SalesPrice / 10),
                        Message: ''
                    }, 'last');
                    $this.method.updateTotal();
                }
            });
        },

        btnRemoveItem_click() {
            if (syn.uicontrols.$opengrid.getSelectedItem('grdOrderLine') == null) {
                syn.$w.alert('삭제할 품목을 선택하세요');
                return;
            }

            syn.uicontrols.$opengrid.removeRow('grdOrderLine');
            $this.method.updateTotal();
        },

        async btnQuote_click() {
            const lines = $this.method.getLines();
            if ($this.method.validate(lines) == false) {
                return;
            }

            const result = await $demo.call({
                functionID: 'GF01',
                commandType: 'F',
                values: {
                    PartnerCode: syn.$l.get('ddlPartnerCode').value,
                    LinesJson: JSON.stringify(lines.map(({ LineNo, ItemCode, Qty }) => ({ LineNo: Number(LineNo), ItemCode, Qty: Number(Qty) })))
                },
                outputs: ['Grid', 'Form']
            });
            if (result == null) {
                return;
            }

            const [quoteLines, summary] = result;
            lines.forEach((line, rowIndex) => {
                const quote = quoteLines.find((item) => item.LineNo == line.LineNo);
                syn.uicontrols.$opengrid.updateRow('grdOrderLine', {
                    UnitPrice: quote.UnitPrice, DiscountRate: quote.DiscountRate, SupplyAmount: quote.SupplyAmount, VatAmount: quote.VatAmount, Message: quote.Message
                }, rowIndex);
            });
            $this.method.updateTotal();
            syn.$l.get('lblCredit').textContent = `${summary.CreditMessage} (여신 잔액 ${$demo.number(summary.CreditRemain)}원)`;
        },

        btnSave_click() {
            if ($this.method.validate($this.method.getLines()) == true) {
                syn.$w.transactionAction('MD01');
            }
        },

        grdOrderLine_cellEditEnd(elID, rowIndex, field, oldValue, newValue, row) {
            if (['Qty', 'UnitPrice', 'DiscountRate'].includes(field) == false) {
                return;
            }

            const value = { ...row, [field]: newValue };
            const supplyAmount = Math.floor(Number(value.Qty) * Number(value.UnitPrice) * (100 - Number(value.DiscountRate)) / 100);
            syn.uicontrols.$opengrid.updateRow(elID, { SupplyAmount: supplyAmount, VatAmount: Math.floor(supplyAmount / 10), Message: '' }, rowIndex);
            $this.method.updateTotal();
        },

        btnAttach_click() {
            const uploadOptions = syn.uicontrols.$fileclient.getFileSetting('sfcAttach');
            if (uploadOptions == null) {
                syn.$w.alert('파일 저장소를 찾지 못했습니다. repository 모듈과 ERPLM01 저장소를 확인하세요');
                return;
            }

            uploadOptions.dependencyID = syn.$l.get('txtOrderNo').value;
            uploadOptions.fileUpdateCallback = 'sfcAttach_callback';
            uploadOptions.minHeight = 440;
            syn.uicontrols.$fileclient.uploadUI(uploadOptions);
        },

        sfcAttach_callback() {
            $this.method.loadFiles();
        }
    },

    method: {
        async loadPartners() {
            const [partners] = await $demo.call({ functionID: 'LD01', outputs: ['Grid'], noProgress: true });
            const list = syn.$l.get('ddlPartnerCode');
            list.replaceChildren(new Option('거래처를 선택하세요', ''), ...partners.map((partner) => new Option(`${partner.PartnerName} (${partner.Grade}등급)`, partner.PartnerCode)));
        },

        async loadOrder(orderNo) {
            const result = await $demo.call({ functionID: 'GD01', values: { OrderNo: orderNo }, outputs: ['Form', 'Grid'] });
            if (result == null) {
                return;
            }

            const [order, lines] = result;
            syn.$l.get('txtOrderNo').value = order.OrderNo;
            syn.$l.get('ddlPartnerCode').value = order.PartnerCode;
            syn.$l.get('txtRemark').value = order.Remark;
            syn.uicontrols.$datepicker.setValue('dtpOrderDate', order.OrderDate);
            syn.uicontrols.$datepicker.setValue('dtpDueDate', order.DueDate);
            syn.uicontrols.$opengrid.setValue('grdOrderLine', lines.map((line) => ({ OrderNo: order.OrderNo, ...line })));
            $this.method.setEditable(order.Status);
            $this.method.updateTotal();
            $this.method.loadFiles();
        },

        setEditable(status) {
            const names = { DRAFT: '작성', CONFIRMED: '확정', SHIPPED: '출하', CANCELED: '취소' };
            const isDraft = status == 'DRAFT';
            const isSaved = syn.$l.get('txtOrderNo').value != '';
            $this.prop.status = status;
            syn.$l.get('lblStatus').textContent = isSaved ? names[status] : '신규';
            ['btnSave', 'btnAddItem', 'btnRemoveItem', 'btnQuote', 'ddlPartnerCode', 'txtRemark'].forEach((id) => {
                syn.$l.get(id).disabled = isDraft == false;
            });
            syn.$l.get('btnAttach').disabled = isSaved == false;
        },

        getLines() {
            return syn.uicontrols.$opengrid.getGridData('grdOrderLine').filter((line) => line.Flag != 'D');
        },

        validate(lines) {
            if (syn.$l.get('ddlPartnerCode').value == '') {
                syn.$w.alert('거래처를 선택하세요');
                return false;
            }

            if (lines.length == 0) {
                syn.$w.alert('품목을 한 개 이상 추가하세요');
                return false;
            }

            const invalid = lines.find((line) => Number.isInteger(Number(line.Qty)) == false || Number(line.Qty) <= 0 || Number(line.DiscountRate) < 0 || Number(line.DiscountRate) > 30);
            if (invalid) {
                syn.$w.alert(`${invalid.ItemName}의 수량은 1 이상, 할인율은 0에서 30 사이로 입력하세요`);
                return false;
            }

            return true;
        },

        updateTotal() {
            const lines = $this.method.getLines();
            const supplyAmount = lines.reduce((sum, line) => sum + Number(line.SupplyAmount), 0);
            const vatAmount = lines.reduce((sum, line) => sum + Number(line.VatAmount), 0);
            syn.$l.get('lblLineCount').textContent = `${lines.length}건`;
            syn.$l.get('lblSupplyAmount').textContent = $demo.number(supplyAmount);
            syn.$l.get('lblVatAmount').textContent = $demo.number(vatAmount);
            syn.$l.get('lblTotalAmount').textContent = $demo.number(supplyAmount + vatAmount);
        },

        loadFiles() {
            syn.uicontrols.$fileclient.getItems('sfcAttach', syn.$l.get('txtOrderNo').value, (files) => {
                const container = syn.$l.get('divFiles');
                if (Array.isArray(files) == false || files.length == 0) {
                    container.textContent = '첨부한 파일이 없습니다.';
                    return;
                }

                container.replaceChildren(...files.map((file) => {
                    const link = document.createElement('a');
                    link.className = 'd-block';
                    link.href = file.AbsolutePath;
                    link.textContent = `${file.FileName} (${syn.uicontrols.$fileclient.toFileLengthString(file.Length)})`;
                    return link;
                }));
            });
        }
    }
};
