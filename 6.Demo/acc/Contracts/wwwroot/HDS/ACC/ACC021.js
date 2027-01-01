'use strict';
let $ACC021 = {
    config: {
        dataSource: {
            PartnerCode: { CodeColumnID: 'PartnerCode', ValueColumnID: 'PartnerName', DataSource: [] }
        }
    },

    transaction: {
        MD01: {
            inputs: [
                { type: 'Row', dataFieldID: 'MainForm' },
                { type: 'List', dataFieldID: 'JournalLine' },
                { type: 'Row', dataFieldID: 'MainForm' }
            ],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', '전표를 저장했습니다. 전표·승인 화면에서 승인을 요청하세요');
                $this.method.loadJournal(syn.$l.get('txtJournalNo').value);
            }
        }
    },

    hook: {
        async pageInit() {
            const [partners] = await $acc.call({ functionID: 'LD01', outputs: ['Grid'], noProgress: true }) || [[]];
            $this.config.dataSource.PartnerCode.DataSource = [{ PartnerCode: '', PartnerName: '' }, ...partners];
        },

        pageLoad() {
            $acc.start(async () => {
                const journalNo = syn.$r.query('journalNo');
                if ($string.isNullOrEmpty(journalNo) == false) {
                    await $this.method.loadJournal(journalNo);
                }
                else {
                    $this.method.setEditable('DRAFT');
                }
            });
        }
    },

    event: {
        btnList_click() {
            const journalNo = syn.$l.get('txtJournalNo').value;
            location.href = `/view/ACC/ACC020.html${journalNo ? `?journalNo=${encodeURIComponent(journalNo)}` : ''}`;
        },

        btnNew_click() {
            location.href = '/view/ACC/ACC021.html';
        },

        btnAddLine_click() {
            $acc.openPopup({
                title: '계정과목 찾기',
                src: '/view/ACC/ACC011.html',
                onResponse(account) {
                    const difference = $this.method.getDifference();
                    $this.method.addLine(account, '', Math.max(-difference, 0), Math.max(difference, 0));
                }
            });
        },

        btnRemoveLine_click() {
            if (syn.uicontrols.$auigrid.getSelectedItem('grdJournalLine') == null) {
                syn.$w.alert('삭제할 분개를 선택하세요');
                return;
            }

            syn.uicontrols.$auigrid.removeRow('grdJournalLine');
            $this.method.updateTotal();
        },

        btnSplitVat_click() {
            const rowIndex = syn.uicontrols.$auigrid.getActiveRowIndex('grdJournalLine');
            const line = syn.uicontrols.$auigrid.getSelectedItem('grdJournalLine');
            if (line == null || Number(line.Debit) <= 0) {
                syn.$w.alert('부가세가 포함된 차변 분개를 선택하세요');
                return;
            }

            const supplyAmount = Math.round(Number(line.Debit) / 1.1);
            const vatAmount = Number(line.Debit) - supplyAmount;
            syn.uicontrols.$auigrid.updateRow('grdJournalLine', { Debit: supplyAmount }, rowIndex);
            $this.method.addLine({ AccountCode: '1350', AccountName: '부가세대급금' }, '', vatAmount, 0);
        },

        btnSave_click() {
            const lines = $this.method.getLines();
            if (syn.$l.get('txtDescription').value.trim() == '') {
                syn.$w.alert('적요를 입력하세요');
                return;
            }

            if (lines.length == 0) {
                syn.$w.alert('분개를 한 개 이상 추가하세요');
                return;
            }

            const invalid = lines.find((line) => {
                const debit = Number(line.Debit);
                const credit = Number(line.Credit);
                return Number.isInteger(debit) == false || Number.isInteger(credit) == false || debit < 0 || credit < 0 || (debit > 0) == (credit > 0);
            });
            if (invalid) {
                syn.$w.alert(`${invalid.AccountName}의 차변과 대변 가운데 한쪽에만 1 이상의 정수를 입력하세요`);
                return;
            }

            syn.$w.transactionAction('MD01');
        },

        grdJournalLine_afterChange() {
            $this.method.updateTotal();
        },

        btnAttach_click() {
            const uploadOptions = syn.uicontrols.$fileclient.getFileSetting('sfcAttach');
            if (uploadOptions == null) {
                syn.$w.alert('파일 저장소를 찾지 못했습니다. repository 모듈과 ACCLM01 저장소를 확인하세요');
                return;
            }

            uploadOptions.dependencyID = syn.$l.get('txtJournalNo').value;
            uploadOptions.fileUpdateCallback = 'sfcAttach_callback';
            uploadOptions.minHeight = 440;
            syn.uicontrols.$fileclient.uploadUI(uploadOptions);
        },

        sfcAttach_callback() {
            $this.method.loadFiles();
        }
    },

    method: {
        addLine(account, partnerCode, debit, credit) {
            const lineNo = Math.max(0, ...syn.uicontrols.$auigrid.getGridData('grdJournalLine').map((line) => Number(line.LineNo))) + 1;
            syn.uicontrols.$auigrid.insertRow('grdJournalLine', { rowIndex: 'last', values: {
                JournalNo: syn.$l.get('txtJournalNo').value,
                LineNo: lineNo,
                AccountCode: account.AccountCode,
                AccountName: account.AccountName,
                PartnerCode: partnerCode,
                Debit: debit,
                Credit: credit,
                Remark: ''
            } });
            $this.method.updateTotal();
        },

        async loadJournal(journalNo) {
            const result = await $acc.call({ functionID: 'GD01', values: { JournalNo: journalNo }, outputs: ['Form', 'Grid'] });
            if (result == null) {
                return;
            }

            const [journal, lines] = result;
            syn.$l.get('txtJournalNo').value = journal.JournalNo;
            syn.$l.get('txtDescription').value = journal.Description;
            syn.uicontrols.$datepicker.setValue('dtpJournalDate', journal.JournalDate);
            syn.uicontrols.$auigrid.setValue('grdJournalLine', lines.map((line) => ({ JournalNo: journal.JournalNo, ...line })));
            syn.$l.get('divReject').textContent = `반려 사유: ${journal.RejectReason}`;
            syn.$l.get('divReject').classList.toggle('hidden', journal.Status != 'REJECTED');
            $this.method.setEditable(journal.Status);
            $this.method.updateTotal();
            $this.method.loadFiles();
        },

        setEditable(status) {
            const names = { DRAFT: '작성', REQUESTED: '승인 요청', POSTED: '승인', REJECTED: '반려' };
            const isSaved = syn.$l.get('txtJournalNo').value != '';
            const isEditable = ['DRAFT', 'REJECTED'].includes(status);
            syn.$l.get('lblStatus').textContent = isSaved ? names[status] : '신규';
            ['btnSave', 'btnAddLine', 'btnRemoveLine', 'btnSplitVat', 'txtDescription'].forEach((id) => {
                syn.$l.get(id).disabled = isEditable == false;
            });
            syn.$l.get('btnAttach').disabled = isSaved == false;
        },

        getLines() {
            return syn.uicontrols.$auigrid.getGridData('grdJournalLine').filter((line) => line.Flag != 'D');
        },

        getDifference() {
            return $this.method.getLines().reduce((sum, line) => sum + Number(line.Debit) - Number(line.Credit), 0);
        },

        updateTotal() {
            const lines = $this.method.getLines();
            const debit = lines.reduce((sum, line) => sum + Number(line.Debit), 0);
            const credit = lines.reduce((sum, line) => sum + Number(line.Credit), 0);
            syn.$l.get('lblLineCount').textContent = `${lines.length}건`;
            syn.$l.get('lblDebitTotal').textContent = $acc.number(debit);
            syn.$l.get('lblCreditTotal').textContent = $acc.number(credit);
            syn.$l.get('lblDifference').textContent = $acc.number(debit - credit);
            syn.$l.get('lblDifference').classList.toggle('text-danger', debit != credit);
        },

        loadFiles() {
            syn.uicontrols.$fileclient.getItems('sfcAttach', syn.$l.get('txtJournalNo').value, (files) => {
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
