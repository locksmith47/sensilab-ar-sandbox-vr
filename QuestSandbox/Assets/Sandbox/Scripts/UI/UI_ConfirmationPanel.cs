//  
//  UI_ConfirmationPanel.cs
//
//	Copyright 2021 SensiLab, Monash University <sensilab@monash.edu>
//
//  This file is part of sensilab-ar-sandbox.
//
//  sensilab-ar-sandbox is free software: you can redistribute it and/or modify
//  it under the terms of the GNU General Public License as published by
//  the Free Software Foundation, either version 3 of the License, or
//  (at your option) any later version.
// 
//  sensilab-ar-sandbox is distributed in the hope that it will be useful,
//  but WITHOUT ANY WARRANTY; without even the implied warranty of
//  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//  GNU General Public License for more details.
// 
//  You should have received a copy of the GNU General Public License
//  along with sensilab-ar-sandbox.  If not, see <https://www.gnu.org/licenses/>.
//

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;


namespace ARSandbox
{
    public class UI_ConfirmationPanel : MonoBehaviour
    {
        public CalibrationManager CalibrationManager;
        public Image UI_InfoTextBG;
        public Button AcceptButton;
        public Button CancelButton;
        public Text AcceptButtonText;
        public Text CancelButtonText;
        public Text ConfirmationText;
        public GeologySimulation.UI_GeologyFileMenu UI_GeologyFileMenu;

        public const string CANCEL_TEXT = "Are you sure you want to cancel this current calibration? \n (The previous calibration will be used)";
        public const string GEOLOGY_DELETE_TEXT = "Are you sure you want to delete the geology file: \"{0}\"?\n (This action cannot be undone)";
        public const string GEOLOGY_OPEN_TEXT = "Are you sure you want to open the geology file: \"{0}\"?\n (All unsaved progress will be lost)";
        public const string GEOLOGY_REPLACE_FILE = "Are you sure you want to save over the geology file: \"{0}\"?";

        public void SetUpCalibrationCancelPanel()
        {
            CancelButton.onClick.RemoveAllListeners();
            CancelButton.onClick.AddListener(ClosePanel);
            CancelButton.gameObject.SetActive(true);

            AcceptButton.GetComponent<Image>().color = new Color(255.0f / 255.0f, 70 / 255.0f, 0);
            AcceptButton.onClick.RemoveAllListeners();
            AcceptButton.onClick.AddListener(CalibrationManager.UI_CancelCalibration);
            AcceptButton.interactable = true;
            AcceptButton.gameObject.SetActive(true);

            CancelButtonText.text = "Back To Calibration";
            AcceptButtonText.text = "Cancel Calibration";

            UI_InfoTextBG.color = new Color(1, 1, 1);
            ConfirmationText.text = CANCEL_TEXT;

            CalibrationManager.OnCalibration += OnCalibration;
            CalibrationManager.OnCalibrationComplete += OnCalibrationComplete;
        }

        public void SetUpGeologyFileDeletePanel(string filename)
        {
            CancelButton.onClick.RemoveAllListeners();
            CancelButton.onClick.AddListener(ClosePanel);
            CancelButton.gameObject.SetActive(true);

            AcceptButton.GetComponent<Image>().color = new Color(255.0f / 255.0f, 70 / 255.0f, 0);
            AcceptButton.onClick.RemoveAllListeners();
            AcceptButton.onClick.AddListener(ClosePanel);
            AcceptButton.onClick.AddListener(UI_GeologyFileMenu.Accept_DeleteCurrentGeology);
            AcceptButton.interactable = true;
            AcceptButton.gameObject.SetActive(true);

            CancelButtonText.text = "Cancel";
            AcceptButtonText.text = "Delete";

            UI_InfoTextBG.color = new Color(1, 1, 1);
            ConfirmationText.text = string.Format(GEOLOGY_DELETE_TEXT, filename);
        }

        public void SetUpGeologyFileSelectPanel(string filename)
        {
            CancelButton.onClick.RemoveAllListeners();
            CancelButton.onClick.AddListener(ClosePanel);
            CancelButton.gameObject.SetActive(true);

            AcceptButton.GetComponent<Image>().color = new Color(0, 1, 0);
            AcceptButton.onClick.RemoveAllListeners();
            AcceptButton.onClick.AddListener(ClosePanel);
            AcceptButton.onClick.AddListener(UI_GeologyFileMenu.Accept_SelectGeologyFile);
            AcceptButton.interactable = true;
            AcceptButton.gameObject.SetActive(true);

            CancelButtonText.text = "Cancel";
            AcceptButtonText.text = "Open";

            UI_InfoTextBG.color = new Color(1, 1, 1);
            ConfirmationText.text = string.Format(GEOLOGY_OPEN_TEXT, filename);
        }

        public void SetUpGeologyFileReplacePanel(string filename)
        {
            CancelButton.onClick.RemoveAllListeners();
            CancelButton.onClick.AddListener(ClosePanel);
            CancelButton.gameObject.SetActive(true);

            AcceptButton.GetComponent<Image>().color = new Color(0, 1, 0);
            AcceptButton.onClick.RemoveAllListeners();
            AcceptButton.onClick.AddListener(ClosePanel);
            AcceptButton.onClick.AddListener(UI_GeologyFileMenu.Accept_SaveOverCurrentGeology);
            AcceptButton.interactable = true;
            AcceptButton.gameObject.SetActive(true);

            CancelButtonText.text = "Cancel";
            AcceptButtonText.text = "Save";

            UI_InfoTextBG.color = new Color(1, 1, 1);
            ConfirmationText.text = string.Format(GEOLOGY_REPLACE_FILE, filename);
        }

        private void ClosePanel()
        {
            this.gameObject.SetActive(false);
        }

        private void OnCalibration()
        {
            this.gameObject.SetActive(false);
        }

        private void OnCalibrationComplete()
        {
            this.gameObject.SetActive(false);
        }
    }
}
